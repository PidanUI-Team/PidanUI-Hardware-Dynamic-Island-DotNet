using System.Threading;
using System.Windows;
using DynamicIsland.Native;
using DynamicIsland.Services;
using DynamicIsland.Services.Interfaces;
using DynamicIsland.ViewModels;
using DynamicIsland.Views;
using Microsoft.Extensions.DependencyInjection;
using MonitorModule;

namespace DynamicIsland;

/// <summary>应用入口：集中注册跨项目服务、全局异常钩子与窗口生命周期。</summary>
public partial class App : Application
{
    // Local\\ 前缀把互斥体与激活事件限制在当前登录会话，避免跨用户串扰。
    private const string SingleInstanceMutexName = @"Local\PidanUI_Hardware_Dynamic_Island_SingleInstance";
    private const string ActivateEventName = @"Local\PidanUI_Hardware_Dynamic_Island_Activate";

    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _activateEvent;
    private RegisteredWaitHandle? _activateWait;
    private bool _ownsSingleInstance;

    private IServiceProvider? _services;
    private IslandViewModel? _viewModel;
    private IslandWindow? _islandWindow;
    private SettingsWindow? _settingsWindow;
    private ReportWindow? _reportWindow;
    private ReportViewModel? _reportViewModel;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 第二实例只发激活信号后立即退出，不初始化任何服务或托盘。
        if (!TryBecomePrimaryInstance())
        {
            Shutdown();
            return;
        }

        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        WindowApi.InitializeDpi();

        ServiceCollection services = new();
        // PhotoService / FullscreenDetector 的定时器必须绑定 UI 线程 Dispatcher。
        services.AddSingleton(Dispatcher);
        services.AddSingleton<IConfigService, ConfigService>();
        services.AddSingleton<IScaleService, DpiScaleService>();
        services.AddSingleton<IThemeService, ThemeService>();
        services.AddSingleton<ISamplingService, SamplingService>();
        services.AddSingleton<IFullscreenDetector>(_ => new FullscreenDetector(Dispatcher));
        services.AddSingleton<IAutoStartService, AutoStartService>();
        services.AddSingleton<IPhotoService, PhotoService>();
        services.AddSingleton<IErrorReportService, ErrorReportService>();
        services.AddSingleton<ITrayService, TrayService>();
        services.AddSingleton<IslandViewModel>();
        services.AddTransient<SettingsViewModel>();
        services.AddTransient<ReportViewModel>();
        services.AddSingleton<IslandWindow>();

        _services = services.BuildServiceProvider();
        IErrorReportService error = _services.GetRequiredService<IErrorReportService>();
        error.RegisterViewer(ShowReport);
        RegisterExceptionHooks(error);

        _viewModel = _services.GetRequiredService<IslandViewModel>();
        _viewModel.OpenSettingsRequested += OpenSettings;
        _viewModel.UploadRequested += OpenUploadDialog;
        _viewModel.ExitRequested += ExitApplication;

        _islandWindow = _services.GetRequiredService<IslandWindow>();
        IPhotoService photo = _services.GetRequiredService<IPhotoService>();
        ITrayService tray = _services.GetRequiredService<ITrayService>();
        tray.Initialize(
            () => Dispatcher.Invoke(() => _viewModel.RestoreFromTrayCommand.Execute(null)),
            () => Dispatcher.Invoke(OpenSettings),
            () => Dispatcher.Invoke(() => _viewModel.NextPhotoCommand.Execute(null)),
            () => Dispatcher.Invoke(OpenUploadDialog),
            () => Dispatcher.Invoke(ExitApplication));

        _services.GetRequiredService<IAutoStartService>().MigrateLegacyVbs();
        photo.Scan();
        _services.GetRequiredService<IFullscreenDetector>().Start();
        _services.GetRequiredService<ISamplingService>().Start();
        _islandWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_services is not null)
        {
            _services.GetRequiredService<ISamplingService>().Stop();
            _services.GetRequiredService<IFullscreenDetector>().Stop();
            _services.GetRequiredService<ITrayService>().Dispose();
            _services.GetRequiredService<ISamplingService>().Dispose();
        }

        _viewModel?.Dispose();
        (_services as IDisposable)?.Dispose();
        ReleaseSingleInstance();
        base.OnExit(e);
    }

    // ==== 单实例 ====
    // 先创建激活事件再抢互斥体：即使第二实例抢先 Set，AutoReset 事件也会
    // 保持已 signalling 状态，直到主实例注册等待后消费，不会丢失激活请求。
    private bool TryBecomePrimaryInstance()
    {
        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName, out _);
        _singleInstanceMutex = new Mutex(false, SingleInstanceMutexName, out _);

        bool acquired;
        try
        {
            acquired = _singleInstanceMutex.WaitOne(0, false);
        }
        catch (AbandonedMutexException)
        {
            // 上次进程异常退出遗留的互斥体，当前实例接管。
            acquired = true;
        }

        if (!acquired)
        {
            _activateEvent.Set();
            ReleaseSingleInstance();
            return false;
        }

        _ownsSingleInstance = true;
        _activateWait = ThreadPool.RegisterWaitForSingleObject(
            _activateEvent,
            static (state, _) =>
            {
                App app = (App)state!;
                app.Dispatcher.Invoke(app.ActivateExistingWindow);
            },
            this,
            Timeout.Infinite,
            executeOnlyOnce: false);
        return true;
    }

    private void ReleaseSingleInstance()
    {
        try
        {
            _activateWait?.Unregister(null);
        }
        catch
        {
            // 回调执行中注销失败不影响进程退出。
        }

        _activateWait = null;
        _activateEvent?.Dispose();
        _activateEvent = null;

        if (_singleInstanceMutex is not null)
        {
            if (_ownsSingleInstance)
            {
                try
                {
                    _singleInstanceMutex.ReleaseMutex();
                }
                catch
                {
                    // 未持有或已释放时忽略。
                }
            }

            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            _ownsSingleInstance = false;
        }
    }

    private void ActivateExistingWindow()
    {
        if (_islandWindow is null || _viewModel is null)
        {
            return;
        }

        if (!_islandWindow.IsVisible || _viewModel.Collapsed || _viewModel.HiddenForFullscreen)
        {
            _viewModel.RestoreFromTrayCommand.Execute(null);
            _islandWindow.BringToFrontIfNeeded();
            return;
        }

        _islandWindow.Activate();
        _islandWindow.Focus();
        _islandWindow.BringToFrontIfNeeded();
    }

    private void RegisterExceptionHooks(IErrorReportService error)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception exception)
            {
                error.Record("应用域", exception);
            }
        };

        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;
            error.Show(args.Exception);
        };
    }

    // ==== 设置面板 ====
    // 模态窗口只保留一个实例；重复入口（托盘/齿轮）置前，不嵌套 ShowDialog。
    private void OpenSettings()
    {
        if (_services is null || _viewModel is null)
        {
            return;
        }

        if (_settingsWindow is { IsVisible: true } existing)
        {
            existing.Activate();
            existing.Focus();
            return;
        }

        SettingsViewModel viewModel = _services.GetRequiredService<SettingsViewModel>();
        SettingsWindow window = new(viewModel) { Owner = _islandWindow };
        _settingsWindow = window;
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_settingsWindow, window))
            {
                _settingsWindow = null;
            }
        };
        window.ShowDialog();
    }

    // ==== 报告窗口 ====
    private void ShowReport(string text)
    {
        Dispatcher.Invoke(() =>
        {
            if (_services is null)
            {
                return;
            }

            if (_reportWindow is null || !_reportWindow.IsLoaded)
            {
                // ReportWindow 构造函数已订阅 CloseRequested；这里不再重复订阅，
                // 否则窗口自身 Close() 触发 Closed 置空字段后，第二个处理器会空引用。
                ReportViewModel viewModel = _services.GetRequiredService<ReportViewModel>();
                ReportWindow window = new(viewModel);
                _reportViewModel = viewModel;
                _reportWindow = window;
                window.Closed += (_, _) =>
                {
                    if (ReferenceEquals(_reportWindow, window))
                    {
                        _reportWindow = null;
                        _reportViewModel = null;
                    }
                };
            }

            ReportWindow report = _reportWindow;
            _reportViewModel!.ReportText = text;
            if (report.IsVisible)
            {
                report.Activate();
                report.Focus();
            }
            else
            {
                report.Show();
            }

            report.BeginTopmost();
        });
    }

    private async void OpenUploadDialog()
    {
        if (_services is null || _viewModel is null)
        {
            return;
        }

        Microsoft.Win32.OpenFileDialog dialog = new()
        {
            Multiselect = true,
            Filter = "图片|*.png;*.jpg;*.jpeg;*.bmp;*.webp;*.gif",
            Title = "选择轮换图",
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        IPhotoService photo = _services.GetRequiredService<IPhotoService>();
        int saved = await photo.UploadAsync(dialog.FileNames);
        if (saved > 0 && !photo.Enabled)
        {
            _viewModel.TogglePhotoModeCommand.Execute(true);
        }
    }

    private void ExitApplication()
    {
        _settingsWindow?.Close();
        _reportWindow?.Close();
        Shutdown();
    }
}

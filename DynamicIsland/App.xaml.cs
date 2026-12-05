using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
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
    // Local\\ 前缀把互斥体限制在当前登录会话，避免跨用户串扰。
    private const string SingleInstanceMutexName = @"Local\PidanUI_Hardware_Dynamic_Island";

    private Mutex? _singleInstanceMutex;

    private IServiceProvider? _services;
    private IslandViewModel? _viewModel;
    private IslandWindow? _islandWindow;
    private SettingsWindow? _settingsWindow;
    private ReportWindow? _reportWindow;
    private ReportViewModel? _reportViewModel;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 配置写在程序目录；目录不可写时提权重启一次（用户取消 UAC 则继续运行）。
        if (!IsAdministrator() && !CanWriteProgramDirectory() && TryRestartElevated())
        {
            Shutdown();
            return;
        }

        // 与 UseHelp 一致：抢不到互斥体就直接激活已有进程，然后退出。
        if (!TryAcquireSingleInstance())
        {
            ActivateExistingInstance();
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
        ReleaseSingleInstanceMutex();
        base.OnExit(e);
    }

    // ==== 权限与提权 ====
    private static bool IsAdministrator()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    private static bool CanWriteProgramDirectory()
    {
        try
        {
            string probe = Path.Combine(AppContext.BaseDirectory, $".write-probe-{Environment.ProcessId}.tmp");
            File.WriteAllText(probe, string.Empty);
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryRestartElevated()
    {
        string? executable = Environment.ProcessPath;
        if (string.IsNullOrEmpty(executable))
        {
            return false;
        }

        try
        {
            ProcessStartInfo start = new(executable)
            {
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = AppContext.BaseDirectory,
            };
            _ = Process.Start(start);
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // 用户取消 UAC，不反复弹窗。
            return false;
        }
        catch
        {
            return false;
        }
    }

    // ==== 单实例 ====
    // 与 UseHelp 同口径：构造时直接占有命名 Mutex，抢不到就说明已有实例。
    private bool TryAcquireSingleInstance()
    {
        try
        {
            _singleInstanceMutex = new Mutex(true, SingleInstanceMutexName, out bool createdNew);
            if (!createdNew)
            {
                _singleInstanceMutex.Dispose();
                _singleInstanceMutex = null;
                return false;
            }

            return true;
        }
        catch (AbandonedMutexException ex)
        {
            // 上次异常退出遗留的互斥体；异常对象里的实例已由当前进程接管。
            _singleInstanceMutex = ex.Mutex;
            return _singleInstanceMutex is not null;
        }
    }

    private static void ActivateExistingInstance()
    {
        string processName = Process.GetCurrentProcess().ProcessName;
        foreach (Process process in Process.GetProcessesByName(processName))
        {
            if (process.Id == Environment.ProcessId)
            {
                continue;
            }

            try
            {
                // 主实例可能刚启动或刚从托盘恢复，等输入初始化完成再取句柄。
                _ = process.WaitForInputIdle(1000);
            }
            catch
            {
                // 没有消息循环的进程会抛异常，继续尝试读句柄。
            }

            nint handle = process.MainWindowHandle;
            if (handle == nint.Zero)
            {
                try
                {
                    process.Refresh();
                }
                catch
                {
                    // 进程已退出时忽略。
                }

                handle = process.MainWindowHandle;
            }

            if (handle != nint.Zero)
            {
                WindowApi.BringToFront(handle);
                return;
            }
        }
    }

    private void ReleaseSingleInstanceMutex()
    {
        if (_singleInstanceMutex is null)
        {
            return;
        }

        try
        {
            _singleInstanceMutex.ReleaseMutex();
        }
        catch
        {
            // 非持有者退出时忽略。
        }

        _singleInstanceMutex.Dispose();
        _singleInstanceMutex = null;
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

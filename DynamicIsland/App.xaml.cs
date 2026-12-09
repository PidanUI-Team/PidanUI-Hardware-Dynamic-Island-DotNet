using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Interop;
using DynamicIsland.Models;
using DynamicIsland.Native;
using DynamicIsland.Services;
using DynamicIsland.Services.Interfaces;
using DynamicIsland.ViewModels;
using DynamicIsland.Views;
using Microsoft.Extensions.DependencyInjection;
using MonitorModule;
using MonitorModule.Models;

namespace DynamicIsland;

/// <summary>应用入口：集中注册跨项目服务、全局异常钩子与窗口生命周期。</summary>
public partial class App : Application
{
    // Local\\ 前缀把互斥体限制在当前登录会话，避免跨用户串扰。
    private const string SingleInstanceMutexName = @"Local\PidanUI_Hardware_Dynamic_Island";
    private const string ActivationEventName = @"Local\PidanUI_Hardware_Dynamic_Island_Activate";

    // 主实例在此记录自己的 PID；第二实例据此精确授予前台权限，避免按进程名误匹配同名进程。
    private static readonly string PidFilePath = Path.Combine(AppContext.BaseDirectory, "single-instance.pid");

    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _activationEvent;
    private CancellationTokenSource? _activationListenerCancellation;
    private Task? _activationListenerTask;
    private bool _isExiting;

    // 错误弹窗节流：同一处代码反复抛异常时，避免无休止弹出报告窗口抢焦点。
    private const int MaxErrorPopups = 5;
    private static readonly TimeSpan ErrorPopupCooldown = TimeSpan.FromSeconds(3);
    private DateTime _lastErrorPopupAt = DateTime.MinValue;
    private int _errorPopupCount;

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

        // 提前创建激活事件，避免主实例取得互斥体后尚未建好窗口时漏掉激活请求。
        _activationEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivationEventName);

        // 抢不到互斥体就通知已有实例，然后退出。
        if (!TryAcquireSingleInstance())
        {
            ActivateExistingInstance(_activationEvent);
            _activationEvent.Dispose();
            _activationEvent = null;
            Shutdown();
            return;
        }

        StartActivationListener();
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        ServiceCollection services = new();
        // PhotoService 的定时器必须绑定 UI 线程 Dispatcher。
        services.AddSingleton(Dispatcher);
        services.AddSingleton<IConfigService, ConfigService>();
        services.AddSingleton<ILogService, LogService>();
        services.AddSingleton<IScaleService, DpiScaleService>();
        services.AddSingleton<IThemeService, ThemeService>();
        services.AddSingleton<ISamplingService, SamplingService>();
        services.AddSingleton<IDeviceInfoService, DeviceInfoService>();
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
        ILogService log = _services.GetRequiredService<ILogService>();
        error.RegisterViewer(ShowReport);
        RegisterExceptionHooks(error, log);
        log.Info($"灵动岛启动，版本 {AppConstants.ProgramVersion}，日志目录：{log.LogDirectory}");

        // 自启动脚本迁移必须在创建 IslandViewModel 之前完成：
        // VM 构造时就会读 AutoStart 状态，迁移晚了界面会显示迁移前的旧值。
        _services.GetRequiredService<IAutoStartService>().MigrateLegacyVbs();

        _viewModel = _services.GetRequiredService<IslandViewModel>();
        _viewModel.OpenSettingsRequested += OpenSettings;
        _viewModel.UploadRequested += OpenUploadDialog;
        _viewModel.ExitRequested += ExitApplication;

        _islandWindow = _services.GetRequiredService<IslandWindow>();
        ITrayService tray = _services.GetRequiredService<ITrayService>();
        tray.Initialize(
            () => Dispatcher.Invoke(() => _viewModel.RestoreFromTrayCommand.Execute(null)),
            () => Dispatcher.Invoke(OpenSettings),
            () => Dispatcher.Invoke(() => _viewModel.NextPhotoCommand.Execute(null)),
            () => Dispatcher.Invoke(OpenUploadDialog),
            () => Dispatcher.Invoke(ExitApplication),
            () => _viewModel.PhotoOn);

        _services.GetRequiredService<ISamplingService>().Start();
        _islandWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _isExiting = true;
        _services?.GetRequiredService<ILogService>().Info("灵动岛退出");
        StopActivationListener();

        if (_services is not null)
        {
            _services.GetRequiredService<ISamplingService>().Stop();
            _services.GetRequiredService<ITrayService>().Dispose();
            _services.GetRequiredService<ISamplingService>().Dispose();
        }

        _viewModel?.Dispose();
        (_services as IDisposable)?.Dispose();
        DeleteOwnerPid();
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
    // 对已存在的 Mutex 也尝试非阻塞获取，避免前一实例释放后对象句柄尚未销毁的竞争窗口。
    private bool TryAcquireSingleInstance()
    {
        try
        {
            _singleInstanceMutex = new Mutex(false, SingleInstanceMutexName, out _);
            if (!_singleInstanceMutex.WaitOne(0))
            {
                _singleInstanceMutex.Dispose();
                _singleInstanceMutex = null;
                return false;
            }

            WriteOwnerPid();
            return true;
        }
        catch (AbandonedMutexException)
        {
            // WaitOne 抛出异常时当前进程已经接管被遗弃的互斥体。
            if (_singleInstanceMutex is not null)
            {
                WriteOwnerPid();
            }

            return _singleInstanceMutex is not null;
        }
    }

    // ==== 主实例 PID 记录 ====
    private void WriteOwnerPid()
    {
        try
        {
            File.WriteAllText(PidFilePath, Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        catch
        {
            // 程序目录只读时写不进 PID 文件，第二实例会回退到进程名匹配。
        }
    }

    private void DeleteOwnerPid()
    {
        try
        {
            File.Delete(PidFilePath);
        }
        catch
        {
            // 文件不存在或被占用时忽略；残留文件会因 PID 校验失败被忽略。
        }
    }

    private static void ActivateExistingInstance(EventWaitHandle activationEvent)
    {
        int currentSessionId = Process.GetCurrentProcess().SessionId;
        int? pid = TryReadOwnerPid();
        if (pid is int ownerPid && IsOwnerProcess(ownerPid, currentSessionId))
        {
            _ = WindowApi.AllowSetForegroundWindow((uint)ownerPid);
        }
        else
        {
            // PID 文件缺失或失效（目录只读 / 残留过期文件）时回退到同会话同进程名匹配。
            string processName = Process.GetCurrentProcess().ProcessName;
            foreach (Process process in Process.GetProcessesByName(processName))
            {
                using (process)
                {
                    if (process.Id == Environment.ProcessId)
                    {
                        continue;
                    }

                    try
                    {
                        if (process.SessionId == currentSessionId)
                        {
                            _ = WindowApi.AllowSetForegroundWindow((uint)process.Id);
                            break;
                        }
                    }
                    catch (InvalidOperationException)
                    {
                        // 进程可能在枚举后退出；激活事件仍可由实际主实例处理。
                    }
                    catch (Win32Exception)
                    {
                        // 无法读取会话信息时继续通知；不依赖进程句柄完成激活。
                    }
                    catch
                    {
                        // 其他异常
                    }
                }
            }
        }

        activationEvent.Set();
    }

    private static int? TryReadOwnerPid()
    {
        try
        {
            if (!File.Exists(PidFilePath))
            {
                return null;
            }

            string text = File.ReadAllText(PidFilePath).Trim();
            return int.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, out int pid) ? pid : null;
        }
        catch
        {
            return null;
        }
    }

    private static bool IsOwnerProcess(int pid, int sessionId)
    {
        try
        {
            using Process process = Process.GetProcessById(pid);
            return process.SessionId == sessionId
                && process.ProcessName == Process.GetCurrentProcess().ProcessName;
        }
        catch
        {
            return false;
        }
    }

    private void StartActivationListener()
    {
        _activationListenerCancellation = new CancellationTokenSource();
        CancellationToken cancellationToken = _activationListenerCancellation.Token;
        EventWaitHandle activationEvent = _activationEvent
            ?? throw new InvalidOperationException("The activation event has not been initialized.");

        _activationListenerTask = Task.Run(() =>
        {
            WaitHandle[] waitHandles = [activationEvent, cancellationToken.WaitHandle];
            while (WaitHandle.WaitAny(waitHandles) == 0)
            {
                if (Dispatcher.HasShutdownStarted)
                {
                    return;
                }

                try
                {
                    _ = Dispatcher.BeginInvoke(ActivateMainWindow);
                }
                catch (InvalidOperationException) when (Dispatcher.HasShutdownStarted)
                {
                    return;
                }
                catch
                {
                    // 意外异常只跳过本次，不终止监听循环，下个激活请求仍会处理。
                }
            }
        });
    }

    private void ActivateMainWindow()
    {
        if (_isExiting || _islandWindow is null || _viewModel is null)
        {
            return;
        }

        if (!_islandWindow.IsVisible || _viewModel.Collapsed)
        {
            _viewModel.RestoreFromTrayCommand.Execute(null);
            WindowApi.BringToFront(new WindowInteropHelper(_islandWindow).EnsureHandle());
            return;
        }

        _islandWindow.Activate();
        _islandWindow.Focus();
        WindowApi.BringToFront(new WindowInteropHelper(_islandWindow).EnsureHandle());
    }

    private void StopActivationListener()
    {
        _activationListenerCancellation?.Cancel();
        _activationListenerTask?.GetAwaiter().GetResult();
        _activationListenerCancellation?.Dispose();
        _activationListenerCancellation = null;
        _activationListenerTask = null;
        _activationEvent?.Dispose();
        _activationEvent = null;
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

    private void RegisterExceptionHooks(IErrorReportService error, ILogService log)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception exception)
            {
                error.Record("应用域", exception);
                log.Error("应用域未处理异常", exception);
            }
        };

        DispatcherUnhandledException += (_, args) =>
        {
            log.Error("界面线程未处理异常", args.Exception);
            error.Record("界面线程", args.Exception);

            // 内存耗尽、栈溢出、访问违例这类异常无法安全恢复，交给系统终止进程，
            // 吞掉只会让程序在未知状态下继续运行并二次崩溃。
            if (IsFatal(args.Exception))
            {
                args.Handled = false;
                return;
            }

            args.Handled = true;

            // 同一处代码在 UI 事件里反复抛异常时，弹窗必须节流，否则会不断抢焦点。
            if (_errorPopupCount >= MaxErrorPopups || DateTime.UtcNow - _lastErrorPopupAt < ErrorPopupCooldown)
            {
                return;
            }

            _lastErrorPopupAt = DateTime.UtcNow;
            _errorPopupCount++;
            error.Show(args.Exception);
        };
    }

    /// <summary>无法安全恢复的异常，不参与"吞掉并继续"的处理策略。</summary>
    private static bool IsFatal(Exception exception) => exception is
        OutOfMemoryException
        or AccessViolationException
        or InsufficientExecutionStackException
        or StackOverflowException
        or System.Runtime.InteropServices.SEHException
        or BadImageFormatException;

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

        _services.GetRequiredService<ILogService>().Info("打开设置面板");
        SettingsViewModel viewModel = _services.GetRequiredService<SettingsViewModel>();
        SettingsWindow window = new(viewModel) { Owner = _islandWindow };
        _settingsWindow = window;
        window.Closed += (_, _) =>
        {
            // 面板是临时 VM，关闭时必须退订主 VM，否则每次打开都会泄漏一个事件处理器。
            viewModel.Detach();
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

            if (_reportWindow is null || _reportViewModel is null || !_reportWindow.IsLoaded)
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
            _reportViewModel.ReportText = text;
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

        // async void 里的异常会直接变成未处理异常弹窗，这里必须自己兜住：
        // 选图对话框被杀软/资源管理器占用、图片路径失效都可能抛。
        try
        {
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

            if (saved == 0)
            {
                _services.GetRequiredService<ILogService>().Info("所选图片全部导入失败");
            }
        }
        catch (Exception ex)
        {
            RecordBackgroundFailure(ex);
        }
    }

    /// <summary>后台入口（托盘菜单、按钮回调）的统一异常兜底：记日志、进历史，不打断界面。</summary>
    private void RecordBackgroundFailure(Exception exception)
    {
        if (_services is null)
        {
            return;
        }

        _services.GetRequiredService<ILogService>().Error("图片上传失败", exception);
        _services.GetRequiredService<IErrorReportService>().Record("图片上传", exception);
    }

    private void ExitApplication()
    {
        _settingsWindow?.Close();
        _reportWindow?.Close();
        Shutdown();
    }
}

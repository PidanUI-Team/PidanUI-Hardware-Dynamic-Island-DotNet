using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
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
    // 距上次弹窗超过该窗口视为一轮新的异常，清零计数，避免运行期累计 5 次后永久静默。
    private static readonly TimeSpan ErrorPopupResetWindow = TimeSpan.FromMinutes(1);
    private DateTime _lastErrorPopupAt = DateTime.MinValue;
    private int _errorPopupCount;

    private bool _isHandlingFatal;
    private bool _samplingReleased;
    private bool _restarting;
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
        services.AddSingleton<IUpdateService, UpdateService>();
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
        // 灵动岛是唯一常驻窗口：被直接关闭（Alt+F4 / 任务栏关闭）后，WPF 窗口不能再 Show，
        // 只会剩下托盘图标和仍在监听的激活请求——那正是"幽灵 HWND + 关闭后 Show 抛异常"的来源。
        // 因此关闭窗口即视为退出程序；退出流程自身触发的 Closed 用 _isExiting 排除。
        _islandWindow.Closed += (_, _) =>
        {
            if (!_isExiting && !Dispatcher.HasShutdownStarted)
            {
                ExitApplication();
            }
        };

        ITrayService tray = _services.GetRequiredService<ITrayService>();
        tray.Initialize(
            () => Dispatcher.Invoke(() =>
            {
                if (!_isExiting && _islandWindow is { IsClosed: false })
                {
                    _viewModel.RestoreFromTrayCommand.Execute(null);
                }
            }),
            () => Dispatcher.Invoke(OpenSettings),
            () => Dispatcher.Invoke(ExitApplication));

        _services.GetRequiredService<ISamplingService>().Start();
        _islandWindow.Show();

        // 界面已经可见后再做后台检查：自动更新失败（离线、镜像抖动）只写日志，不打扰启动。
        if (_services.GetRequiredService<IConfigService>().AutoUpdate)
        {
            _ = AutoUpdateAsync();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _isExiting = true;
        _services?.GetRequiredService<ILogService>().Info("灵动岛退出");
        StopActivationListener();

        if (_services is not null)
        {
            // 致命异常路径已经析构过采样服务，这里再碰一次会在退出时二次抛 ObjectDisposedException。
            if (!_samplingReleased)
            {
                _services.GetRequiredService<ISamplingService>().Stop();
            }

            _services.GetRequiredService<ITrayService>().Dispose();

            if (!_samplingReleased)
            {
                _services.GetRequiredService<ISamplingService>().Dispose();
            }
        }

        _viewModel?.Dispose();
        (_services as IDisposable)?.Dispose();

        // 重启时新进程已经写好 PID 文件，老进程删掉会把新实例的 PID 抹成空文件。
        if (!_restarting)
        {
            DeleteOwnerPid();
        }

        ReleaseSingleInstanceMutex();
        base.OnExit(e);
    }

    // ==== 自动更新 ====
    /// <summary>
    /// 启动后的后台自动更新：检查 → 下载 → 校验 → 静默安装 → 退出，安装器装完自行拉起新版本。
    /// 全程不弹窗：离线、镜像抖动、校验失败都只写日志，下次启动再试。
    /// </summary>
    private async Task AutoUpdateAsync()
    {
        if (_services is null)
        {
            return;
        }

        ILogService log = _services.GetRequiredService<ILogService>();
        IConfigService config = _services.GetRequiredService<IConfigService>();
        IUpdateService update = _services.GetRequiredService<IUpdateService>();

        // 调试时绝不自动装包：会把调试会话连同正在调试的程序一起静默替换掉。
        if (Debugger.IsAttached)
        {
            log.Info("自动更新：检测到调试器，跳过");
            return;
        }

        // 便携版 / 构建输出目录不在安装器登记的位置：自动覆盖安装只会在 Program Files 旁边
        // 多出一份副本，旧副本仍被开机自启指向，形成双实例。这类运行方式留给用户手动装包。
        if (!IsRunningFromInstallDirectory())
        {
            log.Info("自动更新：当前不是安装版目录，跳过（便携版请手动运行安装包）");
            return;
        }

        // 总预算覆盖「检查 4 个候选 + 下载换源」的最坏情况，超时即放弃本次，不影响本次运行。
        using CancellationTokenSource cts = new(TimeSpan.FromMinutes(10));
        try
        {
            UpdateCheckResult check = await update.CheckAsync(config.UpdateSource, cts.Token).ConfigureAwait(false);
            if (!check.HasUpdate || check.Release is null)
            {
                log.Info(check.Error is null ? "自动更新：已是最新版本" : $"自动更新：检查失败（{check.Error}）");
                return;
            }

            log.Info($"自动更新：发现新版本 {check.LatestVersion}（来源 {check.Source}）");
            UpdateDownloadResult result = await update.DownloadAsync(check.Release, null, cts.Token)
                .ConfigureAwait(false);
            if (!result.Success || result.InstallerPath is null)
            {
                log.Warn($"自动更新：下载失败（{result.Error}）");
                return;
            }

            // 无人值守安装只接受校验通过的包：发布未提供摘要时无法排除镜像投毒，
            // 宁可保留安装包等用户在设置页手动确认，也不静默执行来源不明的二进制。
            if (!result.ChecksumVerified)
            {
                log.Warn($"自动更新：安装包无可用摘要，跳过自动安装（{result.ChecksumNote}）");
                return;
            }

            await Dispatcher.InvokeAsync(() =>
            {
                if (_isExiting)
                {
                    return;
                }

                try
                {
                    update.StartInstaller(result.InstallerPath);
                    log.Info("自动更新：已启动静默安装，程序退出");
                    ExitApplication();
                }
                catch (Exception ex)
                {
                    // 启动安装器失败不能让灵动岛退出：用户还在用当前版本。
                    log.Warn($"自动更新：启动安装程序失败（{ex.Message}）");
                }
            });
        }
        catch (OperationCanceledException)
        {
            log.Info("自动更新：检查或下载超时，放弃本次自动更新");
        }
        catch (Exception ex)
        {
            log.Warn($"自动更新：后台流程异常（{ex.Message}）");
        }
    }

    // ==== 权限与提权 ====
    /// <summary>
    /// 判断当前是否跑在安装器登记的目录里：安装器（PrivilegesRequired=lowest）把 InstallLocation
    /// 写在当前用户卸载项下。键缺失或路径不符即视为便携版，自动更新不覆盖安装。
    /// </summary>
    private static bool IsRunningFromInstallDirectory()
    {
        try
        {
            using Microsoft.Win32.RegistryKey? key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{F5C2E0D2-DBF1-4C09-889B-FDC233C12774}_is1");
            if (key?.GetValue("InstallLocation") is not string location || location.Length == 0)
            {
                return false;
            }

            string installed = Path.TrimEndingDirectorySeparator(Path.GetFullPath(location));
            string current = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory));
            return string.Equals(installed, current, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            // 注册表被策略限制时按便携版处理，宁可少装一次也不误覆盖。
            return false;
        }
    }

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
        // 退出流程中窗口可能已被关闭（Shutdown 会先关窗，OnExit 才置 _isExiting），
        // 这时再 RestoreFromTray → Show 必抛“关闭窗口后无法设置可见性”，因此把四个前置条件都判上。
        if (_isExiting
            || Dispatcher.HasShutdownStarted
            || _islandWindow is null
            || _islandWindow.IsClosed
            || _viewModel is null)
        {
            return;
        }

        if (!_islandWindow.IsVisible || _viewModel.Collapsed)
        {
            _viewModel.RestoreFromTrayCommand.Execute(null);
            BringIslandToFront();
            return;
        }

        _islandWindow.Activate();
        _islandWindow.Focus();
        BringIslandToFront();
    }

    /// <summary>按已缓存的 HWND 置前：句柄为零（窗口从未创建或已关闭）时跳过，绝不 EnsureHandle 造新窗口。</summary>
    private void BringIslandToFront()
    {
        nint handle = _islandWindow?.Handle ?? nint.Zero;
        if (handle != nint.Zero)
        {
            WindowApi.BringToFront(handle);
        }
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

            // 内存耗尽、栈溢出、访问违例这类异常无法安全恢复：既不能吞掉继续跑，
            // 也不该让进程直接消失。改为冻结监控、定格读数，再交给用户决定是否重启。
            if (IsFatal(args.Exception))
            {
                args.Handled = true;
                HandleFatalException(args.Exception, log);
                return;
            }

            args.Handled = true;

            // 同一处代码在 UI 事件里反复抛异常时，弹窗必须节流，否则会不断抢焦点；
            // 但长时间平静后要开始新一轮计数，不能一次累计到上限就永久不再提示。
            DateTime now = DateTime.UtcNow;
            if (now - _lastErrorPopupAt >= ErrorPopupResetWindow)
            {
                _errorPopupCount = 0;
            }

            if (_errorPopupCount >= MaxErrorPopups || now - _lastErrorPopupAt < ErrorPopupCooldown)
            {
                return;
            }

            _lastErrorPopupAt = now;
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

    /// <summary>
    /// 致命异常的唯一出口：先把界面定格，再问用户要不要重启。
    /// 这里的任何一步都可能再次抛异常，所以整体包在 try 里，失败即退出进程。
    /// </summary>
    private void HandleFatalException(Exception exception, ILogService log)
    {
        // 处理过程中再次触发（例如弹窗本身失败）：不再尝试任何 UI 操作，直接退出。
        if (_isHandlingFatal)
        {
            log.Error("处理致命异常过程中再次抛出致命异常，直接退出", exception);
            _restarting = false;
            BeginShutdown();
            return;
        }

        _isHandlingFatal = true;
        log.Error("遇到无法安全恢复的异常，冻结监控模块", exception);

        // 退出过程中再抛致命异常：弹窗只会卡住关闭流程，直接收尾。
        if (_isExiting)
        {
            ReleaseSamplingUnderFatal(log);
            _restarting = false;
            BeginShutdown();
            return;
        }

        try
        {
            // 顺序不能换：先冻结并析构采样服务，再恢复窗口。
            // 反过来的话 RestoreFromTray 会把冻结解除，界面会先闪一帧新数值。
            ReleaseSamplingUnderFatal(log);
            RestoreWindowForFatalError();

            if (_services?.GetRequiredService<IConfigService>().SilentRestart == true)
            {
                log.Info("已启用静默重启，直接重启程序");
                RestartApplication(log);
                return;
            }

            if (AskRestartAfterFatal() == MessageBoxResult.Yes)
            {
                RestartApplication(log);
                return;
            }

            // 用户关掉提示或选择退出：不再让程序带着未知状态继续跑。
            log.Info("用户选择退出程序");
            ExitApplication();
        }
        catch (Exception handlerFailure)
        {
            log.Error("致命异常处理本身失败，直接退出", handlerFailure);
            _restarting = false;
            BeginShutdown();
        }
    }

    /// <summary>冻结采样并析构服务：读数定格在最后一帧，后台循环与 PDH 句柄一并释放。</summary>
    private void ReleaseSamplingUnderFatal(ILogService log)
    {
        if (_services is null || _samplingReleased)
        {
            return;
        }

        _samplingReleased = true;
        try
        {
            ISamplingService sampling = _services.GetRequiredService<ISamplingService>();
            sampling.Freeze();
            sampling.Dispose();
        }
        catch (Exception ex)
        {
            // 监控模块本来就可能是崩溃源头，释放失败也不能挡住后面的重启/退出流程。
            log.Error("致命异常：释放监控模块失败", ex);
        }
    }

    /// <summary>把灵动岛从托盘状态拉回屏幕，让用户看到定格的读数。</summary>
    private void RestoreWindowForFatalError()
    {
        if (_viewModel is null)
        {
            return;
        }

        Dispatcher.Invoke(() =>
        {
            if (_viewModel.Collapsed)
            {
                _viewModel.RestoreFromTrayCommand.Execute(null);
            }
        });
    }

    private MessageBoxResult AskRestartAfterFatal()
    {
        const string message =
            "程序遇到了无法安全恢复的错误，监控模块已冻结，界面读数停留在最后一帧。\n\n" +
            "继续运行可能导致数据错乱或再次崩溃。是否立即重启程序？\n\n" +
            "是：重启程序\n否（或关闭本提示）：退出程序";

        // 有 owner 时弹窗会跟随灵动岛居中；窗口尚未创建则退回无 owner 重载。
        return _islandWindow is { IsLoaded: true }
            ? MessageBox.Show(_islandWindow, message, "需要重启", MessageBoxButton.YesNo, MessageBoxImage.Error, MessageBoxResult.Yes)
            : MessageBox.Show(message, "需要重启", MessageBoxButton.YesNo, MessageBoxImage.Error, MessageBoxResult.Yes);
    }

    /// <summary>重启自身：必须先放开互斥体，否则新进程会判定"已有实例"而自行退出。</summary>
    private void RestartApplication(ILogService log)
    {
        string? executable = Environment.ProcessPath;
        if (string.IsNullOrEmpty(executable))
        {
            log.Error("重启失败：无法获取可执行文件路径", new InvalidOperationException("Environment.ProcessPath 为空"));
            ExitApplication();
            return;
        }

        // 置位后 OnExit 不再删除 PID 文件，避免抹掉新进程写下的记录。
        _restarting = true;
        ReleaseSingleInstanceMutex();
        StopActivationListener();

        try
        {
            Process.Start(new ProcessStartInfo(executable)
            {
                UseShellExecute = true,
                WorkingDirectory = AppContext.BaseDirectory,
            });
        }
        catch (Exception ex)
        {
            log.Error("重启失败，改为退出程序", ex);
            _restarting = false;
            MessageBox.Show($"自动重启失败：{ex.Message}\n\n程序将退出，请手动启动。", "重启失败", MessageBoxButton.OK, MessageBoxImage.Warning);
            ExitApplication();
            return;
        }

        log.Info("已启动新实例，旧进程退出");
        BeginShutdown();
    }

    // ==== 设置面板 ====
    // 模态窗口只保留一个实例；重复入口（托盘/齿轮）置前，不嵌套 ShowDialog。
    private void OpenSettings()
    {
        // 退出中或灵动岛已关闭时不再开面板：Owner 窗口已销毁，ShowDialog 会连带抛异常。
        if (_services is null || _viewModel is null || _isExiting || _islandWindow is not { IsClosed: false })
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
        // 安装器已拉起后必须退出：新旧进程同时占用单实例互斥体会让新版本起不来。
        // 延后一拍再退，让「安装程序已启动」这行状态先画出来，也避免在命令执行栈里关掉自己的对话框。
        viewModel.UpdateInstallStarted += () => Dispatcher.BeginInvoke(ExitApplication);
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
            // 退出中不再新建报告窗口：Shutdown 阶段 CreateWindow 只会留下没人关的窗口句柄。
            if (_services is null || _isExiting || Dispatcher.HasShutdownStarted)
            {
                return;
            }

            // 只在窗口不存在时重建：IsLoaded 在 Show() 完成前为 false，
            // 用它当条件会在同一轮内重复 new 并丢弃尚未关闭的旧窗口。
            if (_reportWindow is null || _reportViewModel is null)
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

    /// <summary>
    /// 运行期退出的统一入口：先置退出标志，把激活监听、托盘回调与窗口回调挡在外面，再交给 WPF 关窗。
    /// Shutdown 是"先关窗、后进 OnExit"，只依赖 OnExit 里的置位会留下一段窗口期，
    /// 期间第二实例激活或托盘恢复仍可能对已关闭的窗口调用 Show。
    /// </summary>
    private void BeginShutdown()
    {
        _isExiting = true;
        Shutdown();
    }

    private void ExitApplication()
    {
        if (_isExiting)
        {
            return;
        }

        _isExiting = true;
        _settingsWindow?.Close();
        _reportWindow?.Close();
        Shutdown();
    }
}

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace DynamicIsland.Native;

// ==== 窗口 API ====
// 常规调用用 LibraryImport；回调型与 StringBuilder 型保留 DllImport。
// 高 DPI 感知由 app.manifest 声明（PerMonitorV2），WPF 自行适配，不再手动调进程级 API。
internal static partial class WindowApi
{
    [LibraryImport("user32.dll", EntryPoint = "GetForegroundWindow")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
    internal static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll", EntryPoint = "SetForegroundWindow")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetForegroundWindow(nint window);

    [LibraryImport("user32.dll", EntryPoint = "AllowSetForegroundWindow")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool AllowSetForegroundWindow(uint processId);

    [LibraryImport("user32.dll", EntryPoint = "ShowWindowAsync")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ShowWindowAsync(nint window, int command);

    [LibraryImport("user32.dll", EntryPoint = "IsIconic")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsIconic(nint window);

    [LibraryImport("user32.dll", EntryPoint = "IsWindowVisible")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsWindowVisible(nint window);

    [LibraryImport("user32.dll", EntryPoint = "IsZoomed")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsZoomed(nint window);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowPos", SetLastError = true)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetWindowPos(nint window, nint insertAfter, int x, int y, int cx, int cy, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
    internal static partial nint GetWindowLongPtr(nint window, int index);

    [LibraryImport("user32.dll", EntryPoint = "GetAncestor")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
    internal static partial nint GetAncestor(nint window, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "MonitorFromWindow")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
    internal static partial nint MonitorFromWindow(nint window, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW", SetLastError = true)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowRect", SetLastError = true)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetWindowRect(nint window, out Rect rect);

    [LibraryImport("user32.dll", EntryPoint = "GetSystemMetrics")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
    internal static partial int GetSystemMetrics(int index);

    [LibraryImport("shell32.dll", EntryPoint = "SHQueryUserNotificationState")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
    internal static partial int SHQueryUserNotificationState(out int state);

    [LibraryImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
    internal static partial int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate bool EnumWindowsProc(nint window, nint lParam);

    [DllImport("user32.dll", EntryPoint = "EnumWindows", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc callback, nint lParam);

    [DllImport("user32.dll", EntryPoint = "GetWindowThreadProcessId")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    // ==== 为什么这里保留 DllImport ====
    // 源生成器不支持 StringBuilder 输出参数；
    // GetClassNameW 需要用 StringBuilder 接收 UTF-16 类名，因此不能迁移。
    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern int GetClassName(nint window, [Out] StringBuilder className, int maxCount);

    [LibraryImport("user32.dll", EntryPoint = "CreateRoundRectRgn")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
    internal static partial nint CreateRoundRectRgn(int left, int top, int right, int bottom, int width, int height);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowRgn", SetLastError = true)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
    internal static partial int SetWindowRgn(nint window, nint region, [MarshalAs(UnmanagedType.Bool)] bool redraw);

    [LibraryImport("gdi32.dll", EntryPoint = "DeleteObject", SetLastError = true)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DeleteObject(nint handle);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public readonly int Width => Math.Max(0, Right - Left);
        public readonly int Height => Math.Max(0, Bottom - Top);
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MonitorInfo
    {
        public uint Size;
        public Rect Monitor;
        public Rect WorkArea;
        public uint Flags;
    }

    /// <summary>一次全屏判定的完整取证信息，直接写入运行日志。</summary>
    internal readonly record struct FullscreenDetectionResult(
        bool IsFullscreen,
        string Reason,
        string ClassName,
        Rect WindowRect,
        Rect MonitorRect,
        double Coverage,
        int NotificationState)
    {
        public string Detail =>
            $"原因={Reason}，类名={ClassName}，窗口={WindowRect.Width}x{WindowRect.Height}@{WindowRect.Left},{WindowRect.Top}，"
            + $"显示器={MonitorRect.Width}x{MonitorRect.Height}，覆盖率={Coverage:P1}，QUNS={NotificationState}";
    }

    private static readonly string[] DesktopClasses =
        ["Progman", "WorkerW", "Shell_TrayWnd", "MultitaskingViewFrame"];

    // SetWindowPos 的 Z 序锚点：顶层 / 非顶层 / Z 序底部。
    private static readonly nint HwndTopmost = (nint)(-1);
    private static readonly nint HwndNoTopmost = (nint)(-2);
    private static readonly nint HwndBottom = (nint)1;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpNoOwnerZOrder = 0x0200;

    // GA_ROOT：把子窗口拉到顶层窗口；MONITOR_DEFAULTTONEAREST：按窗口找所在显示器。
    private const uint GaRoot = 2;
    private const uint MonitorDefaultToNearest = 2;
    private const int DwmwaCloaked = 14;
    private const int GwlStyle = -16;
    private const long WsCaption = 0x00C00000L;
    private const double CoverageThreshold = 0.95;
    private const int EdgeTolerance = 12;

    /// <summary>
    /// QUNS 快路径 + 全部顶层窗口覆盖率路径。
    /// 不再只看 GetForegroundWindow，浏览器全屏视频即使前台是子窗口也能命中。
    /// </summary>
    internal static FullscreenDetectionResult DetectFullscreen(nint ownHandle)
    {
        int notificationState = 0;
        int hr = SHQueryUserNotificationState(out notificationState);
        // QUNS_BUSY / RUNNING_D3D_FULL_SCREEN / PRESENTATION_MODE / APP（商店应用全屏）。
        if (hr >= 0 && notificationState is 2 or 3 or 4 or 7)
        {
            return new FullscreenDetectionResult(
                true,
                "QUNS 系统信号报告全屏",
                string.Empty,
                default,
                default,
                1,
                notificationState);
        }

        FullscreenDetectionResult? hit = null;
        double bestCoverage = 0;
        string bestClass = string.Empty;
        Rect bestRect = default;
        Rect bestMonitor = default;

        EnumWindowsProc callback = (window, _) =>
        {
            try
            {
                FullscreenDetectionResult candidate = ClassifyWindow(window, ownHandle, notificationState);
                if (candidate.Coverage > bestCoverage)
                {
                    bestCoverage = candidate.Coverage;
                    bestClass = candidate.ClassName;
                    bestRect = candidate.WindowRect;
                    bestMonitor = candidate.MonitorRect;
                }

                if (candidate.IsFullscreen)
                {
                    hit = candidate;
                    return false;
                }
            }
            catch
            {
                // 单个窗口检查失败不影响其余窗口。
            }

            return true;
        };

        _ = EnumWindows(callback, 0);
        if (hit is FullscreenDetectionResult found)
        {
            return found;
        }

        return new FullscreenDetectionResult(
            false,
            $"未发现覆盖窗口，最接近：{bestClass}",
            bestClass,
            bestRect,
            bestMonitor,
            bestCoverage,
            notificationState);
    }

    /// <summary>检查单个顶层窗口是否覆盖所在显示器。</summary>
    private static FullscreenDetectionResult ClassifyWindow(nint window, nint ownHandle, int notificationState)
    {
        nint root = GetAncestor(window, GaRoot);
        if (root == nint.Zero)
        {
            root = window;
        }

        if (root == ownHandle)
        {
            return Miss("自身窗口", notificationState);
        }

        _ = GetWindowThreadProcessId(root, out uint processId);
        if (processId == Environment.ProcessId)
        {
            return Miss("自身进程窗口", notificationState);
        }

        StringBuilder name = new(256);
        int length = GetClassName(root, name, name.Capacity);
        string className = length > 0 ? name.ToString() : string.Empty;
        if (DesktopClasses.Contains(className))
        {
            return Miss($"桌面类 {className}", notificationState, className);
        }

        if (!IsWindowVisible(root) || IsIconic(root))
        {
            return Miss($"隐藏窗口 {className}", notificationState, className);
        }

        if (DwmGetWindowAttribute(root, DwmwaCloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
        {
            return Miss($"cloaked {className}", notificationState, className);
        }

        if (!GetWindowRect(root, out Rect rect))
        {
            return Miss("无法读取窗口矩形", notificationState, className);
        }

        // 普通最大化窗口（带标题栏）不算全屏；无边框的“最大化式全屏视频”仍可命中。
        long style = GetWindowLongPtr(root, GwlStyle).ToInt64();
        bool hasCaption = (style & WsCaption) != 0;
        if (IsZoomed(root) && hasCaption)
        {
            return Miss($"最大化窗口 {className}", notificationState, className, rect);
        }

        nint monitor = MonitorFromWindow(root, MonitorDefaultToNearest);
        MonitorInfo monitorInfo = new() { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
        if (monitor == nint.Zero || !GetMonitorInfo(monitor, ref monitorInfo))
        {
            return Miss("无法读取显示器信息", notificationState, className, rect);
        }

        Rect screen = monitorInfo.Monitor;
        int overlapWidth = Math.Max(0, Math.Min(rect.Right, screen.Right) - Math.Max(rect.Left, screen.Left));
        int overlapHeight = Math.Max(0, Math.Min(rect.Bottom, screen.Bottom) - Math.Max(rect.Top, screen.Top));
        double screenArea = (double)screen.Width * screen.Height;
        double coverage = screenArea <= 0 ? 0 : overlapWidth * (double)overlapHeight / screenArea;

        bool touchesTopLeft = Math.Abs(rect.Left - screen.Left) <= EdgeTolerance
            && Math.Abs(rect.Top - screen.Top) <= EdgeTolerance;
        bool hit = coverage >= CoverageThreshold && touchesTopLeft;
        string reason = hit ? "顶层窗口覆盖率命中" : "覆盖率未达到阈值";
        return new FullscreenDetectionResult(
            hit,
            reason,
            className,
            rect,
            screen,
            coverage,
            notificationState);
    }

    private static FullscreenDetectionResult Miss(
        string reason,
        int notificationState,
        string className = "",
        Rect rect = default)
        => new(false, reason, className, rect, default, 0, notificationState);

    /// <summary>
    /// 全屏期间临时取消置顶并压到 Z 序底部；恢复时按用户配置重建置顶。
    /// 只改运行时窗口状态，不触碰持久化的 topmost 配置。
    /// </summary>
    internal static void ApplyFullscreenZOrder(nint window, bool hidden, bool topmost)
    {
        if (window == nint.Zero)
        {
            return;
        }

        nint insertAfter = hidden ? HwndBottom : topmost ? HwndTopmost : HwndNoTopmost;
        _ = SetWindowPos(window, insertAfter, 0, 0, 0, 0,
            SwpNoMove | SwpNoSize | SwpNoActivate | SwpNoOwnerZOrder);
    }

    /// <summary>把窗口切到前台；最小化时先还原。与 UseHelp 的单实例激活口径一致。</summary>
    internal static void BringToFront(nint window)
    {
        if (window == nint.Zero || GetForegroundWindow() == window)
        {
            return;
        }

        // 置顶窗口本就在最上层，不再争抢焦点。
        const int GwlExStyle = -20;
        const long WsExTopmost = 0x00000008L;
        if (((long)GetWindowLongPtr(window, GwlExStyle) & WsExTopmost) != 0)
        {
            return;
        }

        if (IsIconic(window))
        {
            _ = ShowWindowAsync(window, 9); // SW_RESTORE
        }

        _ = SetForegroundWindow(window);
    }
}

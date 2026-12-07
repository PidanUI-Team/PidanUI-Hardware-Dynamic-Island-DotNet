using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace DynamicIsland.Native;

// ==== 窗口 API ====
// 常规调用用 LibraryImport；GetClassNameW 因 StringBuilder 不受源生成器支持而保留 DllImport。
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

    // GA_ROOT：把子窗口拉到顶层窗口；MONITOR_DEFAULTTONEAREST：按顶层窗口找所在显示器。
    private const uint GaRoot = 2;
    private const uint MonitorDefaultToNearest = 2;
    private const int DwmwaCloaked = 14;
    private const double CoverageThreshold = 0.95;

    /// <summary>
    /// 三路判断：系统通知状态 / 顶层窗口覆盖率 / 排除项。
    /// 任一命中即按全屏处理，判断明细随结果返回供日志使用。
    /// </summary>
    internal static FullscreenDetectionResult DetectFullscreen(nint ownHandle)
    {
        int notificationState = 0;
        int hr = SHQueryUserNotificationState(out notificationState);
        // QUNS_BUSY / RUNNING_D3D_FULL_SCREEN / PRESENTATION_MODE / APP（商店应用全屏）。
        bool systemSignal = hr >= 0 && notificationState is 2 or 3 or 4 or 7;

        nint foreground = GetForegroundWindow();
        if (foreground == nint.Zero)
        {
            return new FullscreenDetectionResult(
                systemSignal,
                systemSignal ? "系统报告全屏且无前台窗口" : "无前台窗口",
                string.Empty,
                default,
                default,
                0,
                notificationState);
        }

        nint root = GetAncestor(foreground, GaRoot);
        if (root == nint.Zero)
        {
            root = foreground;
        }

        // 自己的窗口永远不算全屏，避免设置/报告窗口置前时误隐藏。
        if (root == ownHandle)
        {
            return new FullscreenDetectionResult(false, "前台为自身窗口", string.Empty, default, default, 0, notificationState);
        }

        StringBuilder name = new(256);
        int length = GetClassName(root, name, name.Capacity);
        string className = length > 0 ? name.ToString() : string.Empty;

        // 系统信号优先级最高：独占全屏/演示/商店应用可能没有可测量的普通窗口。
        if (systemSignal)
        {
            return new FullscreenDetectionResult(
                true,
                "系统通知状态报告全屏",
                className,
                default,
                default,
                1,
                notificationState);
        }

        // 覆盖率路径需要排除最大化、隐藏、最小化、cloaked UWP 与桌面类窗口。
        if (DesktopClasses.Contains(className)
            || !IsWindowVisible(root)
            || IsIconic(root)
            || IsZoomed(root))
        {
            return new FullscreenDetectionResult(false, "前台窗口被排除", className, default, default, 0, notificationState);
        }

        if (DwmGetWindowAttribute(root, DwmwaCloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
        {
            return new FullscreenDetectionResult(false, "cloaked UWP 窗口被排除", className, default, default, 0, notificationState);
        }

        if (!GetWindowRect(root, out Rect rect))
        {
            return new FullscreenDetectionResult(false, "无法读取窗口矩形", className, default, default, 0, notificationState);
        }

        nint monitor = MonitorFromWindow(root, MonitorDefaultToNearest);
        MonitorInfo monitorInfo = new() { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
        if (monitor == nint.Zero || !GetMonitorInfo(monitor, ref monitorInfo))
        {
            return new FullscreenDetectionResult(false, "无法读取显示器信息", className, rect, default, 0, notificationState);
        }

        Rect screen = monitorInfo.Monitor;
        int overlapWidth = Math.Max(0, Math.Min(rect.Right, screen.Right) - Math.Max(rect.Left, screen.Left));
        int overlapHeight = Math.Max(0, Math.Min(rect.Bottom, screen.Bottom) - Math.Max(rect.Top, screen.Top));
        double screenArea = (double)screen.Width * screen.Height;
        double coverage = screenArea <= 0 ? 0 : overlapWidth * (double)overlapHeight / screenArea;

        bool touchesTopLeft = rect.Left <= screen.Left + 2 && rect.Top <= screen.Top + 2;
        bool coverageHit = coverage >= CoverageThreshold && touchesTopLeft;
        return new FullscreenDetectionResult(
            coverageHit,
            coverageHit ? "顶层窗口覆盖率命中" : "覆盖率未达到阈值",
            className,
            rect,
            screen,
            coverage,
            notificationState);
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

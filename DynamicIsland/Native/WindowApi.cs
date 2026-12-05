using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace DynamicIsland.Native;

// ==== 窗口与 DPI API ====
// 常规调用用 LibraryImport；GetClassNameW 因 StringBuilder 不受源生成器支持而保留 DllImport。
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

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
    internal static partial nint GetWindowLongPtr(nint window, int index);

    [LibraryImport("user32.dll", EntryPoint = "GetParent")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
    internal static partial nint GetParent(nint window);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowRect", SetLastError = true)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetWindowRect(nint window, out Rect rect);

    [LibraryImport("user32.dll", EntryPoint = "GetSystemMetrics")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
    internal static partial int GetSystemMetrics(int index);

    [LibraryImport("user32.dll", EntryPoint = "SetProcessDPIAware")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetProcessDpiAware();

    [LibraryImport("user32.dll", EntryPoint = "GetDpiForSystem")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
    internal static partial uint GetDpiForSystem();

    [LibraryImport("shcore.dll", EntryPoint = "SetProcessDpiAwareness")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
    internal static partial int SetProcessDpiAwareness(int awareness);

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
    }

    private static readonly string[] DesktopClasses =
        ["Progman", "WorkerW", "Shell_TrayWnd", "MultitaskingViewFrame"];

    /// <summary>前台窗口是否覆盖整个主屏；排除桌面与任务栏类窗口。</summary>
    internal static bool IsFullscreenForeground(nint ownHandle)
    {
        try
        {
            nint foreground = GetForegroundWindow();
            if (foreground == nint.Zero || foreground == ownHandle)
            {
                return false;
            }

            for (nint parent = GetParent(foreground); parent != nint.Zero; parent = GetParent(parent))
            {
                foreground = parent;
            }

            StringBuilder name = new(256);
            int length = GetClassName(foreground, name, name.Capacity);
            if (length == 0)
            {
                // 取不到类名时保守按非全屏处理，避免误隐藏胶囊。
                return false;
            }

            if (DesktopClasses.Contains(name.ToString()))
            {
                return false;
            }

            if (!GetWindowRect(foreground, out Rect rect))
            {
                return false;
            }

            int screenWidth = GetSystemMetrics(0);
            int screenHeight = GetSystemMetrics(1);
            return rect.Left <= 1 && rect.Top <= 1
                && rect.Right >= screenWidth - 1 && rect.Bottom >= screenHeight - 1;
        }
        catch
        {
            return false;
        }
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

    internal static int InitializeDpi()
    {
        try
        {
            if (SetProcessDpiAwareness(2) != 0)
            {
                // PerMonitorV2 不可用时退回进程级 DPI 感知，返回码不影响后续取值。
                _ = SetProcessDpiAware();
            }
        }
        catch
        {
            // 系统版本不支持时保持默认 DPI 感知。
        }

        try
        {
            return (int)GetDpiForSystem();
        }
        catch
        {
            return 96;
        }
    }
}

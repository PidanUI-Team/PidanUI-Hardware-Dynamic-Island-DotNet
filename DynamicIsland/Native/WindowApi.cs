using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace DynamicIsland.Native;

// ==== 窗口 API ====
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

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
    internal static partial nint GetWindowLongPtr(nint window, int index);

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

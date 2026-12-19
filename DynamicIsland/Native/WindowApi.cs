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

    // 区域裁剪是 GDI 函数，位于 gdi32.dll；误写成 user32.dll 会在运行时抛 EntryPointNotFoundException。
    [LibraryImport("gdi32.dll", EntryPoint = "CreateRoundRectRgn")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
    internal static partial nint CreateRoundRectRgn(int left, int top, int right, int bottom, int width, int height);

    // 空矩形区域：收进托盘时用它把窗口区域清空，实现真正隐形（Opacity 在非 layered 窗口下无效）。
    [LibraryImport("gdi32.dll", EntryPoint = "CreateRectRgn")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
    internal static partial nint CreateRectRgn(int left, int top, int right, int bottom);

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

        // 置顶窗口同样需要切到前台：仅设置 WS_EX_TOPMOST 只保证 Z 序层级，
        // 窗口未激活或被其他置顶窗口盖住时，第二实例激活仍要 SetForegroundWindow 才会真正置前。
        if (IsIconic(window))
        {
            _ = ShowWindowAsync(window, 9); // SW_RESTORE
        }

        _ = SetForegroundWindow(window);
    }
}

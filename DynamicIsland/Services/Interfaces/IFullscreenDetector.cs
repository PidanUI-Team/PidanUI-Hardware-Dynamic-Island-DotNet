namespace DynamicIsland.Services.Interfaces;

/// <summary>前台全屏检测，仅状态翻转时发事件。</summary>
public interface IFullscreenDetector
{
    /// <summary>主窗句柄，用于排除自身窗口。</summary>
    IntPtr OwnerHandle { get; set; }

    bool IsEnabled { get; set; }
    bool IsFullscreen { get; }
    event EventHandler<bool>? StateChanged;
    void Start();
    void Stop();
}

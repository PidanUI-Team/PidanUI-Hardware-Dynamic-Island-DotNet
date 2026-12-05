namespace DynamicIsland.Services.Interfaces;

/// <summary>托盘入口：只暴露动作回调，不依赖任何 ViewModel。</summary>
public interface ITrayService : IDisposable
{
    void Initialize(
        Action onRestore,
        Action onSettings,
        Action onNextPhoto,
        Action onUpload,
        Action onExit,
        Func<bool> canNextPhoto,
        Func<string> tooltipText);
    void Show();
    void Hide();
}

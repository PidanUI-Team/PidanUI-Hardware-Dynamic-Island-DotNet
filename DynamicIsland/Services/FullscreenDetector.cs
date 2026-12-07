using System.Windows;
using System.Windows.Threading;
using DynamicIsland.Native;
using DynamicIsland.Services.Interfaces;

namespace DynamicIsland.Services;

/// <summary>
/// 1.5 秒轮询全屏状态；进入全屏需连续两拍确认，退出后立即恢复。
/// 判定与取证由 WindowApi.DetectFullscreen 提供，状态翻转写入运行日志。
/// </summary>
public sealed class FullscreenDetector(Dispatcher dispatcher, ILogService log) : IFullscreenDetector
{
    private const int FullscreenConfirmTicks = 2;
    private readonly DispatcherTimer _timer = new(TimeSpan.FromSeconds(1.5), DispatcherPriority.Background, OnTick, dispatcher);
    private bool _enabled;
    private bool _active;
    private int _fullscreenHits;

    public IntPtr OwnerHandle { get; set; }

    public event EventHandler<bool>? StateChanged;

    public bool IsEnabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value)
            {
                return;
            }

            _enabled = value;
            // 轮询只在该功能开启时运行，禁用时彻底停表，不做空转。
            if (value)
            {
                _timer.Start();
                return;
            }

            _fullscreenHits = 0;
            if (_active)
            {
                SetActive(false, "全屏自动隐藏已关闭");
            }

            _timer.Stop();
        }
    }

    public bool IsFullscreen => _active;

    public void Start()
    {
        if (_enabled)
        {
            _timer.Start();
        }
    }

    public void Stop() => _timer.Stop();

    private static void OnTick(object? sender, EventArgs e)
    {
        if (sender is not FullscreenDetector detector || !detector._enabled)
        {
            return;
        }

        WindowApi.FullscreenDetectionResult result = WindowApi.DetectFullscreen(detector.OwnerHandle);
        if (result.IsFullscreen)
        {
            detector._fullscreenHits++;
            if (detector._fullscreenHits >= FullscreenConfirmTicks)
            {
                detector.SetActive(true, result.Detail);
            }
        }
        else
        {
            detector._fullscreenHits = 0;
            detector.SetActive(false, result.Detail);
        }
    }

    private void SetActive(bool active, string detail)
    {
        if (_active == active)
        {
            return;
        }

        _active = active;
        log.Info($"全屏检测：{(active ? "隐藏灵动岛" : "恢复灵动岛")} - {detail}");
        StateChanged?.Invoke(this, active);
    }
}

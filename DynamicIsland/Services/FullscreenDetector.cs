using System.Windows;
using System.Windows.Threading;
using DynamicIsland.Native;
using DynamicIsland.Services.Interfaces;

namespace DynamicIsland.Services;

/// <summary>
/// 1.5 秒轮询全屏状态；用 -3~+3 的 streak 消抖，掩盖切换瞬间的抖动。
/// 判定与取证由 WindowApi.DetectFullscreen 提供，状态翻转与 streak 变化写入运行日志。
/// </summary>
public sealed class FullscreenDetector(Dispatcher dispatcher, ILogService log) : IFullscreenDetector
{
    private const int StreakMax = 3;
    private const int HideThreshold = 2;
    private const int ShowThreshold = -1;
    private readonly DispatcherTimer _timer = new(TimeSpan.FromSeconds(1.5), DispatcherPriority.Background, OnTick, dispatcher);
    private readonly ILogService _log = log;
    private bool _enabled;
    private bool _active;
    private int _streak;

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

            _streak = 0;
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
        int previous = detector._streak;
        detector._streak = result.IsFullscreen
            ? Math.Min(StreakMax, detector._streak + 1)
            : Math.Max(-StreakMax, detector._streak - 1);

        if (detector._streak != previous)
        {
            detector._log.Info($"全屏检测：streak={detector._streak:+0;-0;0} - {result.Detail}"
                + (detector._enabled ? string.Empty : " [开关已关闭]"));
        }

        // 隐藏要连续两拍确认，退出一拍即恢复，切换时不会闪。
        if (detector._streak >= HideThreshold)
        {
            detector.SetActive(true, result.Detail);
        }
        else if (detector._streak <= ShowThreshold)
        {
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
        _log.Info($"全屏检测：{(active ? "隐藏灵动岛" : "恢复灵动岛")} - {detail}");
        StateChanged?.Invoke(this, active);
    }
}

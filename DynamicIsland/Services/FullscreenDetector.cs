using System.Windows;
using System.Windows.Threading;
using DynamicIsland.Native;
using DynamicIsland.Services.Interfaces;

namespace DynamicIsland.Services;

/// <summary>1.5 秒轮询前台窗口，仅状态翻转时通知界面。</summary>
public sealed class FullscreenDetector(Dispatcher dispatcher) : IFullscreenDetector
{
    private readonly DispatcherTimer _timer = new(TimeSpan.FromSeconds(1.5), DispatcherPriority.Background, OnTick, dispatcher);
    private bool _enabled;
    private bool _active;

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
            }
            else
            {
                if (_active)
                {
                    SetActive(false);
                }

                _timer.Stop();
            }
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
        if (sender is FullscreenDetector detector && detector._enabled)
        {
            detector.SetActive(WindowApi.IsFullscreenForeground(detector.OwnerHandle));
        }
    }

    private void SetActive(bool active)
    {
        if (_active == active)
        {
            return;
        }

        _active = active;
        StateChanged?.Invoke(this, active);
    }
}

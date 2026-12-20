using CommunityToolkit.Mvvm.ComponentModel;
using MonitorModule.Models;

namespace DynamicIsland.ViewModels;

/// <summary>设置面板中的单个监控项开关，与主 VM 状态双向同步。</summary>
public sealed partial class MetricToggleViewModel(
    MetricKind kind,
    string label,
    Func<bool> getter,
    Action<bool> setter,
    Func<bool>? isSupported = null) : ObservableObject
{
    public MetricKind Kind { get; } = kind;
    public string Label { get; } = label;

    /// <summary>当前硬件是否支持该监控项（如台式机没有电池）：不支持时开关置灰。</summary>
    public bool IsSupported => isSupported?.Invoke() ?? true;

    public bool IsEnabled
    {
        get => getter();
        set
        {
            if (value == getter() || !IsSupported)
            {
                return;
            }

            setter(value);
            // 主 VM 可能拒绝这次改动（6 列上限 / 至少保留一列）：立即回读真实状态，
            // 不让开关停在用户点击后的位置，避免"开关开着却没有列"的错觉。
            OnPropertyChanged(nameof(IsEnabled));
        }
    }

    /// <summary>外部配置或硬件能力变化后刷新绑定。</summary>
    public void Refresh()
    {
        OnPropertyChanged(nameof(IsEnabled));
        OnPropertyChanged(nameof(IsSupported));
    }
}

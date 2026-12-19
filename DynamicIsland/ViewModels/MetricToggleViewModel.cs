using CommunityToolkit.Mvvm.ComponentModel;
using MonitorModule.Models;

namespace DynamicIsland.ViewModels;

/// <summary>设置面板中的单个监控项开关，与主 VM 状态双向同步。</summary>
public sealed partial class MetricToggleViewModel : ObservableObject
{
    private readonly Func<bool> _getter;
    private readonly Action<bool> _setter;
    private readonly Func<bool>? _isSupported;

    public MetricToggleViewModel(
        MetricKind kind,
        string label,
        Func<bool> getter,
        Action<bool> setter,
        Func<bool>? isSupported = null)
    {
        Kind = kind;
        Label = label;
        _getter = getter;
        _setter = setter;
        _isSupported = isSupported;
    }

    public MetricKind Kind { get; }
    public string Label { get; }

    /// <summary>当前硬件是否支持该监控项（如台式机没有电池）：不支持时开关置灰。</summary>
    public bool IsSupported => _isSupported?.Invoke() ?? true;

    public bool IsEnabled
    {
        get => _getter();
        set
        {
            if (value == _getter() || !IsSupported)
            {
                return;
            }

            _setter(value);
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

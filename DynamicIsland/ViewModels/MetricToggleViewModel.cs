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
            if (value != _getter() && IsSupported)
            {
                _setter(value);
            }
        }
    }

    /// <summary>外部配置或硬件能力变化后刷新绑定。</summary>
    public void Refresh()
    {
        OnPropertyChanged(nameof(IsEnabled));
        OnPropertyChanged(nameof(IsSupported));
    }
}

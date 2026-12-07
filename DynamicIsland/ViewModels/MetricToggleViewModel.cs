using CommunityToolkit.Mvvm.ComponentModel;
using MonitorModule.Models;

namespace DynamicIsland.ViewModels;

/// <summary>设置面板中的单个监控项开关，与主 VM 状态双向同步。</summary>
public sealed partial class MetricToggleViewModel : ObservableObject
{
    private readonly Func<bool> _getter;
    private readonly Action<bool> _setter;

    public MetricToggleViewModel(MetricKind kind, string label, Func<bool> getter, Action<bool> setter)
    {
        Kind = kind;
        Label = label;
        _getter = getter;
        _setter = setter;
    }

    public MetricKind Kind { get; }
    public string Label { get; }

    public bool IsEnabled
    {
        get => _getter();
        set
        {
            if (value != _getter())
            {
                _setter(value);
            }
        }
    }

    /// <summary>外部配置变化后刷新绑定。</summary>
    public void Refresh() => OnPropertyChanged(nameof(IsEnabled));
}

using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using DynamicIsland.Models;
using MonitorModule.Models;

namespace DynamicIsland.ViewModels;

/// <summary>单个指标列：名称、数值与圆环共享一个绑定模型。</summary>
public sealed partial class MetricColumnViewModel(MetricKind kind, string label, double width) : ObservableObject
{
    public MetricKind Kind { get; } = kind;
    public string Label { get; } = label;
    public double Width { get; } = width;

    [ObservableProperty] private double ratio;
    [ObservableProperty] private string valueText = "—";
    [ObservableProperty] private Brush accent = Brushes.Gray;
    [ObservableProperty] private Brush track = Brushes.Gray;

    public void Update(double ratioValue, string text)
    {
        Ratio = Math.Clamp(ratioValue, 0, 1);
        ValueText = text;
    }

    public void ApplyPalette(ThemePalette palette)
    {
        Accent = palette.Accents.TryGetValue(Kind, out Brush? brush) ? brush : palette.Text;
        Track = palette.Track;
    }
}

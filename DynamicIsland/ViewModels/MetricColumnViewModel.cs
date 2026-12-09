using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using DynamicIsland.Models;
using MonitorModule.Models;

namespace DynamicIsland.ViewModels;

/// <summary>单个指标列：名称、数值与圆环共享一个绑定模型。</summary>
public sealed partial class MetricColumnViewModel(MetricKind kind, string label, double width) : ObservableObject
{
    // 圆环按百分比绘制，变化小于千分之二时视觉上完全不可见，不必触发通知。
    private const double RatioEpsilon = 0.002;

    public MetricKind Kind { get; } = kind;
    public string Label { get; } = label;
    public double Width { get; } = width;

    [ObservableProperty] private double ratio;
    [ObservableProperty] private string valueText = "—";
    [ObservableProperty] private Brush accent = Brushes.Gray;
    [ObservableProperty] private Brush track = Brushes.Gray;

    /// <summary>
    /// 用栈上的文本切片更新读数：内容未变时不重建字符串、不发通知。
    /// 数值抖动远小于显示精度时同样跳过，避免每秒刷新把整条绑定链重新跑一遍。
    /// </summary>
    public void Update(double ratioValue, ReadOnlySpan<char> text)
    {
        double clamped = Math.Clamp(ratioValue, 0, 1);
        if (Math.Abs(clamped - Ratio) > RatioEpsilon)
        {
            Ratio = clamped;
        }

        if (!text.SequenceEqual(ValueText))
        {
            ValueText = new string(text);
        }
    }

    public void ApplyPalette(ThemePalette palette)
    {
        Accent = palette.Accents.TryGetValue(Kind, out Brush? brush) ? brush : palette.Text;
        Track = palette.Track;
    }
}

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

    // 圆环可见变化阈值：小于 0.2% 的抖动不值得触发属性通知与重绘（1 秒一拍时浮点尾差常驻，不能按 double.Epsilon 判定）。
    private const double RatioChangeThreshold = 0.002;

    /// <summary>
    /// 用栈上的文本切片更新读数。Ratio 与 ValueText 必须同步：只要其中一个变化就一起写回，
    /// 否则会出现百分比文本已跳变、圆环却停在旧位置的错位。两者都没变时跳过，不触发通知。
    /// </summary>
    public void Update(double ratioValue, ReadOnlySpan<char> text)
    {
        double clamped = double.IsNaN(ratioValue) ? 0 : Math.Clamp(ratioValue, 0, 1);
        bool ratioChanged = Math.Abs(clamped - Ratio) >= RatioChangeThreshold;
        bool textChanged = !text.SequenceEqual(ValueText);
        if (!ratioChanged && !textChanged)
        {
            return;
        }

        // 同步写回：任一变化都让圆环取本次的比值；文本变了才重建字符串。
        // 这样文本跳变时圆环必然跟到同一拍，不再出现错位。
        Ratio = clamped;
        if (textChanged)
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

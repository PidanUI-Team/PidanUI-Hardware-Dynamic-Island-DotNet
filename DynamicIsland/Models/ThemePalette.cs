using System.Collections.Frozen;
using System.Windows.Media;
using MonitorModule.Models;

namespace DynamicIsland.Models;

/// <summary>一套主题的预构建画刷；切主题只需替换整个 Palette 对象。</summary>
public sealed class ThemePalette(
    string key,
    string label,
    string bgTop,
    string bgBottom,
    string border,
    string borderDeep,
    string track,
    string text,
    string muted,
    string divider,
    string menuBg,
    string menuActive,
    Dictionary<MetricKind, string> accents,
    string dotOk,
    string dotWarn,
    string dotHot,
    string cardBg,
    string cardStroke,
    string itemBg,
    string itemStroke,
    string activeBg,
    string pillOnText,
    string pillOffText,
    string dangerBg,
    string dangerStroke,
    string dangerText,
    string swTrack,
    string swKnob,
    double edgeWidth)
{
    public string Key { get; } = key;
    public string Label { get; } = label;
    public double EdgeWidth { get; } = edgeWidth;
    public Brush BgTop { get; } = Brushed(bgTop);
    public Brush BgBottom { get; } = Brushed(bgBottom);
    public Brush Border { get; } = Brushed(border);
    public Brush BorderDeep { get; } = Brushed(borderDeep);
    public Brush Track { get; } = Brushed(track);
    public Brush Text { get; } = Brushed(text);
    public Brush Muted { get; } = Brushed(muted);
    public Brush Divider { get; } = Brushed(divider);
    public Brush MenuBg { get; } = Brushed(menuBg);
    public Brush MenuActive { get; } = Brushed(menuActive);
    public Brush DotOk { get; } = Brushed(dotOk);
    public Brush DotWarn { get; } = Brushed(dotWarn);
    public Brush DotHot { get; } = Brushed(dotHot);
    public Brush CardBg { get; } = Brushed(cardBg);
    public Brush CardStroke { get; } = Brushed(cardStroke);
    public Brush ItemBg { get; } = Brushed(itemBg);
    public Brush ItemStroke { get; } = Brushed(itemStroke);
    public Brush ActiveBg { get; } = Brushed(activeBg);
    public Brush PillOnText { get; } = Brushed(pillOnText);
    public Brush PillOffText { get; } = Brushed(pillOffText);
    public Brush DangerBg { get; } = Brushed(dangerBg);
    public Brush DangerStroke { get; } = Brushed(dangerStroke);
    public Brush DangerText { get; } = Brushed(dangerText);
    public Brush SwitchTrack { get; } = Brushed(swTrack);
    public Brush SwitchKnob { get; } = Brushed(swKnob);

    /// <summary>
    /// 各监控项强调色，键与 MonitorModule.Models.MetricKind 对应。
    /// 用 FrozenDictionary 固化：主题对象一旦构造完成就不再允许增删改，避免运行期误改共享调色板。
    /// </summary>
    public IReadOnlyDictionary<MetricKind, Brush> Accents { get; } = accents
        .ToFrozenDictionary(pair => pair.Key, pair => (Brush)Brushed(pair.Value));

    // 返回具体类型，避免调用方多一次 Brush 虚调用；对外属性仍保持 Brush 抽象。
    private static SolidColorBrush Brushed(string hex)
    {
        var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        brush.Freeze();
        return brush;
    }
}

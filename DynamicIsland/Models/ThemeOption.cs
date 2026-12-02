namespace DynamicIsland.Models;

/// <summary>
/// 主题下拉项。WPF 绑定只识别公共属性，ValueTuple 的 Item1/Item2 是字段，
/// 用 DisplayMemberPath 会造成下拉项空白。
/// </summary>
public sealed record ThemeOption(string Key, string Label);

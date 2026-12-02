namespace DynamicIsland.Models;

/// <summary>错误历史条目，保留最近 12 条。</summary>
public sealed record ReportEntry(DateTimeOffset At, string Source, string Text);

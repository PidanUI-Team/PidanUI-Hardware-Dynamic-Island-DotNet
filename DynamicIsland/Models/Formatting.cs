using MonitorModule.Models;

namespace DynamicIsland.Models;

/// <summary>读数格式化，口径对齐 Python 版 fmt_speed。</summary>
public static class Formatting
{
    public static string Speed(double bytesPerSecond)
    {
        double value = Math.Max(0, bytesPerSecond);
        if (value < 1024)
        {
            return "0K";
        }

        if (value < 1024 * 1024)
        {
            return $"{value / 1024:0}K";
        }

        double mb = value / (1024 * 1024);
        return mb < 10 ? $"{mb:0.0}M" : $"{mb:0}M";
    }

    public static string Percent(double ratio) => $"{Math.Round(Math.Clamp(ratio, 0, 1) * 100):0}%";

    /// <summary>托盘提示用的一次性快照摘要，不参与实时刷新。</summary>
    public static string TraySummary(SampleSnapshot snapshot)
    {
        List<string> parts =
        [
            $"CPU {Percent(snapshot.CpuUsage)}",
            $"内存 {Percent(snapshot.MemoryUsage)}",
            $"GPU {(snapshot.GpuUsage.HasValue ? Percent(snapshot.GpuUsage.Value) : "—")}",
            $"磁盘 {Percent(snapshot.DiskUsage)}",
            $"网速 {Speed(snapshot.NetworkBytesPerSecond)}/s",
        ];

        if (snapshot.BatteryPercent.HasValue)
        {
            parts.Add($"电池 {Percent(snapshot.BatteryPercent.Value)}");
        }

        return string.Join(" · ", parts);
    }
}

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
}

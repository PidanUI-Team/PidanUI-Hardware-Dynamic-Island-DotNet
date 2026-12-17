using System.Globalization;

namespace DynamicIsland.Models;

/// <summary>
/// 读数格式化，口径对齐 Python 版 fmt_speed。
/// 入口直接写入调用方提供的缓冲（通常是 stackalloc），每秒多列刷新不再产生中间字符串。
/// </summary>
public static class Formatting
{
    /// <summary>无数据或缓冲不足时的占位符。</summary>
    private static ReadOnlySpan<char> Placeholder => "—";

    /// <summary>占用率：四舍五入到整数百分比，写入 buffer 并返回字符数。</summary>
    public static bool TryPercent(double ratio, Span<char> buffer, out int written)
    {
        written = 0;
        // NaN 无法参与 Clamp（结果仍是 NaN），直接按失败处理，由调用方退化为占位符“—”。
        if (double.IsNaN(ratio))
        {
            return false;
        }

        double percent = Math.Round(Math.Clamp(ratio, 0, 1) * 100, MidpointRounding.AwayFromZero);
        if (!percent.TryFormat(buffer, out int digits, "0", CultureInfo.InvariantCulture)
            || digits >= buffer.Length)
        {
            return false;
        }

        buffer[digits] = '%';
        written = digits + 1;
        return true;
    }

    public static ReadOnlySpan<char> Percent(double ratio, Span<char> buffer)
        => TryPercent(ratio, buffer, out int written) ? buffer[..written] : Placeholder;

    /// <summary>网速：小于 1MB/s 显示 K，超过显示 M；与旧 fmt_speed 口径一致。</summary>
    public static bool TrySpeed(double bytesPerSecond, Span<char> buffer, out int written)
    {
        written = 0;
        // Math.Max(0, NaN) 仍是 NaN，放任格式化会产出“NaNM”；统一按失败退化为占位符。
        if (double.IsNaN(bytesPerSecond))
        {
            return false;
        }

        double value = Math.Max(0, bytesPerSecond);
        if (value < 1024)
        {
            return TryWriteLiteral("0K", buffer, out written);
        }

        if (value < 1024 * 1024)
        {
            return TryWriteNumberWithSuffix(value / 1024, "0", 'K', buffer, out written);
        }

        double mb = value / (1024 * 1024);
        return mb < 10
            ? TryWriteNumberWithSuffix(mb, "0.0", 'M', buffer, out written)
            : TryWriteNumberWithSuffix(mb, "0", 'M', buffer, out written);
    }

    public static ReadOnlySpan<char> Speed(double bytesPerSecond, Span<char> buffer)
        => TrySpeed(bytesPerSecond, buffer, out int written) ? buffer[..written] : Placeholder;

    /// <summary>电量文本：“⚡85%”；无电池时返回占位符。</summary>
    public static ReadOnlySpan<char> Battery(float? percent, bool charging, Span<char> buffer)
    {
        if (percent is not float value)
        {
            return Placeholder;
        }

        if (float.IsNaN(value))
        {
            return Placeholder;
        }

        int offset = 0;
        if (charging)
        {
            if (buffer.IsEmpty)
            {
                return Placeholder;
            }

            buffer[offset++] = '⚡';
        }

        double clamped = Math.Round(Math.Clamp(value, 0, 100), MidpointRounding.AwayFromZero);
        if (!clamped.TryFormat(buffer[offset..], out int digits, "0", CultureInfo.InvariantCulture))
        {
            return Placeholder;
        }

        offset += digits;
        if (offset >= buffer.Length)
        {
            return Placeholder;
        }

        buffer[offset] = '%';
        return buffer[..(offset + 1)];
    }

    /// <summary>网速列文本：“↓12K ↑3K”。</summary>
    public static ReadOnlySpan<char> Network(double down, double up, Span<char> buffer)
    {
        int offset = 0;
        if (buffer.IsEmpty)
        {
            return Placeholder;
        }

        buffer[offset++] = '↓';
        if (!TrySpeed(down, buffer[offset..], out int written))
        {
            return Placeholder;
        }

        offset += written;
        if (buffer.Length - offset < 2)
        {
            return Placeholder;
        }

        buffer[offset++] = ' ';
        buffer[offset++] = '↑';
        if (!TrySpeed(up, buffer[offset..], out written))
        {
            return Placeholder;
        }

        offset += written;
        return buffer[..offset];
    }

    private static bool TryWriteLiteral(ReadOnlySpan<char> text, Span<char> buffer, out int written)
    {
        written = 0;
        if (text.Length > buffer.Length)
        {
            return false;
        }

        text.CopyTo(buffer);
        written = text.Length;
        return true;
    }

    private static bool TryWriteNumberWithSuffix(
        double value,
        ReadOnlySpan<char> format,
        char suffix,
        Span<char> buffer,
        out int written)
    {
        written = 0;
        if (!value.TryFormat(buffer, out int digits, format, CultureInfo.InvariantCulture)
            || digits >= buffer.Length)
        {
            return false;
        }

        buffer[digits] = suffix;
        written = digits + 1;
        return true;
    }
}
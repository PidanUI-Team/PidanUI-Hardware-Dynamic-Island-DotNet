using System.Globalization;
using System.IO;
using DynamicIsland.Services.Interfaces;

namespace DynamicIsland.Services;

/// <summary>
/// 轻量运行日志：每天一个 app-yyyy-MM-dd.log，超过 14 天的文件在写入时清理。
/// 所有 IO 异常都被吞掉，日志失败不影响灵动岛运行。
/// </summary>
public sealed class LogService : ILogService
{
    private const int RetentionDays = 14;
    private readonly object _gate = new();
    private DateOnly _lastCleanupDate;

    public string LogDirectory { get; } = Path.Combine(AppContext.BaseDirectory, "Logs");

    public void Info(string message) => Write("INFO", message, null);

    public void Warn(string message) => Write("WARN", message, null);

    public void Error(string message, Exception? exception = null) => Write("ERROR", message, exception);

    private void Write(string level, string message, Exception? exception)
    {
        DateTime now = DateTime.Now;
        string line = $"[{now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] {message}";
        if (exception is not null)
        {
            line += Environment.NewLine + exception;
        }

        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(LogDirectory);
                DateOnly today = DateOnly.FromDateTime(now);
                if (_lastCleanupDate != today)
                {
                    CleanupExpired(today);
                    _lastCleanupDate = today;
                }

                string path = Path.Combine(LogDirectory, $"app-{today:yyyy-MM-dd}.log");
                File.AppendAllText(path, line + Environment.NewLine);
            }
            catch
            {
                // 日志目录不可写时静默降级，不影响主程序。
            }
        }
    }

    private void CleanupExpired(DateOnly today)
    {
        try
        {
            foreach (string file in Directory.EnumerateFiles(LogDirectory, "app-*.log"))
            {
                string dateText = Path.GetFileNameWithoutExtension(file);
                if (dateText.Length <= 4
                    || !DateOnly.TryParseExact(dateText[4..], "yyyy-MM-dd", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out DateOnly fileDate))
                {
                    continue;
                }

                if (today.DayNumber - fileDate.DayNumber >= RetentionDays)
                {
                    File.Delete(file);
                }
            }
        }
        catch
        {
            // 清理失败不影响写入。
        }
    }
}

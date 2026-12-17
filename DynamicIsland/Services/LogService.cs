using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using DynamicIsland.Services.Interfaces;

namespace DynamicIsland.Services;

/// <summary>
/// 轻量运行日志：每天一个 app-yyyy-MM-dd.log，超过 14 天的文件在写入时清理。
/// 写盘由独立后台线程串行执行，调用方（多为 UI 线程）只入队，不被磁盘 IO 阻塞。
/// 所有 IO 异常都被吞掉，日志失败不影响灵动岛运行。
/// </summary>
public sealed class LogService : ILogService, IDisposable
{
    private const int RetentionDays = 14;
    private readonly BlockingCollection<(DateTime At, string Line)> _queue = new();
    private readonly Task _writer;
    private DateOnly _lastCleanupDate;
    private bool _disposed;

    public string LogDirectory { get; } = Path.Combine(AppContext.BaseDirectory, "Logs");

    public LogService()
    {
        // 单线程顺序消费：保持日志行顺序，同时把文件打开/追加/清理全部移出调用线程。
        _writer = Task.Run(WriteLoop);
    }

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

        if (_disposed)
        {
            return;
        }

        try
        {
            _queue.Add((now, line));
        }
        catch (InvalidOperationException)
        {
            // 与 Dispose 并发时队列已标记完成或已释放（ObjectDisposedException 继承自它），丢弃这一行即可。
        }
    }

    private void WriteLoop()
    {
        foreach ((DateTime at, string line) in _queue.GetConsumingEnumerable())
        {
            try
            {
                Directory.CreateDirectory(LogDirectory);
                DateOnly today = DateOnly.FromDateTime(at);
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

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _queue.CompleteAdding();
        try
        {
            // 退出前等待队列落盘，避免最后几条日志（例如“灵动岛退出”）丢失。
            _ = _writer.Wait(TimeSpan.FromSeconds(1));
        }
        catch
        {
            // 退出路径不抛异常。
        }

        _queue.Dispose();
    }
}
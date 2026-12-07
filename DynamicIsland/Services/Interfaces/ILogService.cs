namespace DynamicIsland.Services.Interfaces;

/// <summary>运行日志：按天写入程序目录 Logs，不抛异常影响主程序。</summary>
public interface ILogService
{
    string LogDirectory { get; }
    void Info(string message);
    void Warn(string message);
    void Error(string message, Exception? exception = null);
}

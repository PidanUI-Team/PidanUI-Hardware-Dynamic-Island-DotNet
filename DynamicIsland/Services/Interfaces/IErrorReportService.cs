namespace DynamicIsland.Services.Interfaces;

/// <summary>错误历史与报告窗口入口。</summary>
public interface IErrorReportService
{
    void RegisterViewer(Action<string> viewer);
    string BuildReport(Exception? current = null);
    void Record(string source, Exception exception);
    void Show(Exception? exception = null);
}

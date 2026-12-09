namespace DynamicIsland.Services.Interfaces;

/// <summary>错误历史与报告窗口入口。</summary>
public interface IErrorReportService
{
    void RegisterViewer(Action<string> viewer);

    /// <summary>生成报告文本；纯读取，不写历史（记录请调用 <see cref="Record"/>）。</summary>
    string BuildReport(Exception? current = null);
    void Record(string source, Exception exception);

    /// <summary>生成并展示报告窗口；同样不写历史。</summary>
    void Show(Exception? exception = null);
}

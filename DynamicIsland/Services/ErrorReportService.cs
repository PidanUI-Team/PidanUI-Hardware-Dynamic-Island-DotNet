using System.Globalization;
using System.Text;
using DynamicIsland.Models;
using DynamicIsland.Services.Interfaces;
using MonitorModule;

namespace DynamicIsland.Services;

/// <summary>收集环境、堆栈与最近错误，生成可一键复制的纯文本报告。</summary>
public sealed class ErrorReportService(
    IDeviceInfoService deviceInfo,
    ISamplingService sampling) : IErrorReportService
{
    private readonly object _gate = new();
    private readonly Queue<ReportEntry> _history = new();
    private Action<string>? _viewer;

    /// <summary>由应用启动阶段注册报告窗口的打开方式，避免服务依赖具体窗口。</summary>
    public void RegisterViewer(Action<string> viewer) => _viewer = viewer;

    public void Record(string source, Exception exception)
    {
        lock (_gate)
        {
            _history.Enqueue(new ReportEntry(DateTimeOffset.Now, source, exception.ToString()));
            while (_history.Count > 12)
            {
                _history.Dequeue();
            }
        }
    }

    /// <summary>生成报告文本。不写历史：记录由调用方负责，避免同一异常被记两次。</summary>
    public string BuildReport(Exception? current = null)
    {
        StringBuilder sb = new();
        sb.AppendLine("PidanUI 硬件监控灵动岛错误报告");
        sb.AppendLine($"版本：{AppConstants.ProgramVersion}");
        sb.AppendLine($"时间：{DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}");
        sb.AppendLine($"系统：{Environment.OSVersion} / {(Environment.Is64BitOperatingSystem ? "x64" : "x86")}");
        sb.AppendLine($"CPU：{deviceInfo.CpuName}");
        sb.AppendLine($"GPU：{FormatGpuNames(deviceInfo.GpuNames)}");
        sb.AppendLine($".NET：{Environment.Version}");
        sb.AppendLine($"程序目录：{AppContext.BaseDirectory}");
        sb.AppendLine($"反馈地址：{AppConstants.FeedbackUrl}");
        sb.AppendLine();
        sb.AppendLine("=== 本次错误 ===");
        sb.AppendLine(current?.ToString() ?? "（手动生成，无未处理异常）");
        sb.AppendLine();
        sb.AppendLine("=== 近期错误 ===");

        lock (_gate)
        {
            foreach (ReportEntry item in _history.Reverse())
            {
                sb.AppendLine($"[{item.At:HH:mm:ss}] {item.Source}");
                sb.AppendLine(item.Text);
            }
        }

        sb.AppendLine();
        sb.AppendLine("=== 问题说明 ===");
        return sb.ToString();
    }

    /// <summary>
    /// 与 GPU 菜单共用同一套过滤口径：同名组里剔除不参与采样的降级卡。
    /// 报告是纯文本，同型号卡无法靠索引区分，最后再按名称去重——否则
    /// 两张都采到数的同型号卡、或采样尚无有效数据时，报告仍会列出两行相同名字。
    /// </summary>
    private string FormatGpuNames(IReadOnlyList<string> names)
    {
        if (names.Count == 0)
        {
            return "unknown";
        }

        IReadOnlyList<int> usable = GpuCatalog.GetUsableIndices(names, sampling.ActiveGpuIndices);
        return string.Join(" / ", usable.Select(index => names[index]).Distinct(StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>生成并展示报告；异常本身需要留档时由调用方先调用 Record。</summary>
    public void Show(Exception? exception = null)
    {
        string text = BuildReport(exception);
        _viewer?.Invoke(text);
    }
}

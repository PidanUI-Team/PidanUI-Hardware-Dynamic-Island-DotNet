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
    /// 报告 GPU 文本：先在集合层面剔除降级卡（与菜单共用口径），再按过滤后的索引集合拼接。
    /// 同名且都可用的卡补索引号区分，独名牌保持原名；不再按名称 Distinct 兜底，
    /// 否则两张都采到数的同型号卡会被误合成一张，丢失真实的双卡信息。
    /// </summary>
    private string FormatGpuNames(IReadOnlyList<string> names)
    {
        if (names.Count == 0)
        {
            return "unknown";
        }

        // ==== 集合层面预先过滤 ====
        // 降级卡不进入后续文本拼接；采样未就绪时 GetUsableIndices 整组全留，靠索引号区分同名卡。
        IReadOnlyList<int> usable = GpuCatalog.GetUsableIndices(names, sampling.ActiveGpuIndices);

        // 同名组统计：只有过滤后仍多张同名的卡才需要拼索引号。
        var nameCounts = usable
            .GroupBy(index => names[index], StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);

        return string.Join(" / ", usable.Select(index =>
        {
            string name = names[index];
            return nameCounts[name] > 1 ? $"GPU {index} · {name}" : name;
        }));
    }

    /// <summary>生成并展示报告；异常本身需要留档时由调用方先调用 Record。</summary>
    public void Show(Exception? exception = null)
    {
        string text = BuildReport(exception);
        _viewer?.Invoke(text);
    }
}

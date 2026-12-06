namespace DynamicIsland.Models;

// ==== 尺寸与交互常量 ====
// 全部按 96 DPI 下的逻辑像素记录，WPF 布局坐标本身即 DIP。
public static class AppConstants
{
    public const double StripHeight = 44;
    public const double PadLeft = 80;
    public const double PadRight = 20;
    public const double ColumnGap = 10;
    public const double GearWidth = 34;
    public const double GearDiameter = 22;
    public const double TopOffset = 6;
    public const double MorphGrow = 7;
    public const double MorphWindowPad = 3;

    public const double FitRatio = 0.45;
    public const double FitMin = 0.75;
    public const double FitMax = 1.40;
    public const double FitMaxPercent = 0.92;

    public const double PhotoFadeMs = 320;
    public const int DefaultPhotoInterval = 25;
    public const double NetworkFullScale = 10 * 1024 * 1024;

    /// <summary>面向用户展示的程序版本，与 AssemblyInfo 中的二进制版本分开维护。</summary>
    public const string ProgramVersion = "1.0";

    public const string FeedbackUrl = "https://eggyui.mysxl.cn";
    public const string FeedbackIssueUrl = "https://github.com/PidanUI-Team/PidanUI-Hardware-Dynamic-Island-DotNet/issues/new";
    public const string RepositoryUrl = "https://github.com/PidanUI-Team/PidanUI-Hardware-Dynamic-Island-DotNet";

    /// <summary>反馈邮箱列表（收件人）。</summary>
    public static readonly string[] FeedbackToEmails = ["cfobserver@hotmail.com"];

    /// <summary>反馈邮箱列表（抄送）。</summary>
    public static readonly string[] FeedbackCcEmails =
    [
        "639029983@qq.com",
        "red.blue.light@qq.com",
        "eggycore@outlook.com"
    ];

    /// <summary>生成携带错误报告正文的反馈邮件 mailto 链接。</summary>
    public static string BuildFeedbackMailto(string body)
        => $"mailto:{string.Join(",", FeedbackToEmails)}"
           + $"?cc={string.Join(",", FeedbackCcEmails)}"
           + $"&subject={Uri.EscapeDataString("PidanUI 硬件监控灵动岛错误报告")}"
           + $"&body={Uri.EscapeDataString(body)}";

    public const string ConfigFile = "config.json";
    public const string PhotoFolder = "carousel";

    /// <summary>列宽定义；电池列由硬件能力决定是否加入。</summary>
    public static readonly (string Key, string Label, double Width)[] AllColumns =
    [
        ("cpu", "CPU", 66),
        ("mem", "内存", 66),
        ("gpu", "GPU", 88),
        ("disk", "磁盘", 66),
        ("bat", "电池", 86),
        ("net", "网速", 132),
    ];

    /// <summary>按列定义求和计算总宽；电池列由硬件能力决定是否计入。</summary>
    public static double StripWidth(bool hasBattery)
    {
        var columns = ActiveColumns(hasBattery);
        return PadLeft + columns.Sum(c => c.Width)
             + ColumnGap * (columns.Length - 1)
             + ColumnGap + GearWidth + PadRight;
    }

    /// <summary>
    /// 每列等宽，并把列间距计入列宽，让指标之间的间隔完全一致；
    /// 总宽与 StripWidth() 保持一致。
    /// </summary>
    public static double ColumnWidth(bool hasBattery)
    {
        var columns = ActiveColumns(hasBattery);
        return columns.Sum(c => c.Width) / columns.Length + ColumnGap;
    }

    private static (string Key, string Label, double Width)[] ActiveColumns(bool hasBattery)
        => hasBattery
            ? AllColumns
            : AllColumns.Where(c => c.Key != "bat").ToArray();
}

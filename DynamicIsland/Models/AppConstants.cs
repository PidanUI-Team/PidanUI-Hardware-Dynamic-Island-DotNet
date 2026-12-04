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
    public const double SpringK = 190;
    public const double SpringD = 17;
    public const double PressDip = 1.6;

    public const double FitRatio = 0.45;
    public const double FitMin = 0.75;
    public const double FitMax = 1.40;
    public const double FitMaxPercent = 0.92;

    public const double PhotoFadeMs = 320;
    public const double PhotoScrimTop = 0.52;
    public const double PhotoScrimBottom = 0.66;
    public const int DefaultPhotoInterval = 25;
    public const double NetworkFullScale = 10 * 1024 * 1024;

    /// <summary>面向用户展示的程序版本，与 AssemblyInfo 中的二进制版本分开维护。</summary>
    public const string ProgramVersion = "1.0.0-rc1";

    public const string FeedbackUrl = "https://eggyui.mysxl.cn";
    public const string RepositoryUrl = "https://github.com/PidanUI-Team/PidanUI-Hardware-Dynamic-Island-DotNet";
    public const string ConfigFolder = "config";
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
        ("net", "网速", 96),
    ];

    /// <summary>按 Python 版 strip_width() 的口径计算总宽：无电池 500、有电池 596。</summary>
    public static double StripWidth(bool hasBattery)
    {
        var columns = ActiveColumns(hasBattery);
        return PadLeft + columns.Sum(c => c.Width)
             + ColumnGap * (columns.Length - 1)
             + ColumnGap + GearWidth + PadRight;
    }

    /// <summary>
    /// 每列等宽，并把列间距计入列宽，让指标之间的间隔完全一致；
    /// 总宽仍与 StripWidth() 保持 500 / 596 DIP 不变。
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

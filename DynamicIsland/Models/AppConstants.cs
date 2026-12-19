using System.Reflection;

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
    public const double MorphWindowPad = 3;

    public const double FitRatio = 0.45;
    public const double FitMin = 0.75;
    public const double FitMax = 1.40;
    public const double FitMaxPercent = 0.92;

    public const double PhotoFadeMs = 320;

    /// <summary>监控列数上限：界面最多同时显示 6 列，新增可选列不突破该上限。</summary>
    public const int MaxColumns = 6;

    /// <summary>列内圆环直径；列宽扣除它与右侧间距后即为数值文本可用宽度。</summary>
    public const double ColumnRingSize = 19;

    /// <summary>圆环与数值文本之间的间距。</summary>
    public const double ColumnRingGap = 5;

    /// <summary>轮换图面板相对灵动岛外框的内缩：OuterBorder.Padding(1.4) + InnerBorder.BorderThickness(0.6)。</summary>
    public const double PhotoPanelInset = 2;

    /// <summary>轮换图输出宽度；高度按面板宽高比换算，保证贴进面板后既不变形也不被二次裁切。</summary>
    public const double PhotoOutputWidth = 1200;

    /// <summary>
    /// 轮换图面板的宽高比：固定按满列 6 列计算，不随监控项开关或是否带电池变化
    /// （已移除原本只针对台式机/无电池机器的裁剪尺寸）。必须与 IslandWindow.xaml 中 PhotoLayer 实际占据的区域一致。
    /// </summary>
    public static double PhotoPanelAspect => PhotoPanelWidth / PhotoPanelHeight;

    /// <summary>
    /// 轮换图面板的实际宽度：满列宽减去 OuterBorder.Padding 与 InnerBorder.BorderThickness 的内缩。
    /// 只保留这一个裁剪尺寸；为保证贴图区域与之等比，开启图片背景时灵动岛宽度锁定为满列宽。
    /// </summary>
    public static double PhotoPanelWidth => FullStripWidth - PhotoPanelInset * 2;

    public static double PhotoPanelHeight => StripHeight - PhotoPanelInset * 2;

    public const int DefaultPhotoInterval = 25;
    public const double NetworkFullScale = 10 * 1024 * 1024;

    /// <summary>
    /// 面向用户展示的程序版本，直接取自 AssemblyInfo 的 AssemblyInformationalVersion，
    /// 与二进制版本同源，不再单独维护字符串。读取失败时回退为占位值。
    /// </summary>
    public static string ProgramVersion =>
        Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? "unknown";

    // ==== 在线更新源 ====
    // 更新源按应用内常量维护：主源 GitHub，失败自动回退 AtomGit（gitcode）镜像。
    // 两个源都取 latest（单个对象），响应字段在 UpdateService 内归一。
    public const string GitHubLatestReleaseUrl =
        "https://api.github.com/repos/PidanUI-Team/PidanUI-Hardware-Dynamic-Island-DotNet/releases/latest";
    public const string AtomGitLatestReleaseUrl =
        "https://api.atomgit.com/api/v5/repos/PidanUI-Team/PidanUI-Hardware-Dynamic-Island-DotNet/releases/latest?type=latest";
    /// <summary>GitHub 下载镜像前缀：GitHub 源下载时拼在原始直链前，用于国内网络加速；非 GitHub 源不加。</summary>
    public const string GitHubProxyPrefixV4 = "https://v4.gh-proxy.org/";
    /// <summary>v4 镜像不可用时的备用镜像前缀。</summary>
    public const string GitHubProxyPrefixV6 = "https://v6.gh-proxy.org/";
    public const string UpdateUserAgent = "PidanUI-DynamicIsland-UpdateChecker";
    /// <summary>检查更新接口的超时：只取 release 元数据 JSON，短超时即可。</summary>
    public const int UpdateCheckTimeoutSeconds = 15;
    /// <summary>
    /// 下载安装包的超时：经 gh-proxy 转发时速率可能只有 100~500 KB/s，
    /// 实测 2.78 MB 安装包在备用镜像上需要约 19 秒，必须给足预算，否则传输被中途掐断。
    /// </summary>
    public const int UpdateDownloadTimeoutSeconds = 180;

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

    // ==== 配置结构版本与回滚 ====
    /// <summary>
    /// config.json 的结构版本。低于此值按版本顺序迁移；高于此值（来自更新版本）时
    /// 保留未知键、不回写版本号，确保降级后旧版仍能安全读取。
    /// </summary>
    public const int ConfigSchemaVersion = 1;
    public const string ConfigVersionKey = "config_version";
    /// <summary>v0 时代已下线的键，迁移时删除；全屏遮挡改由关闭「置顶灵动岛」实现。</summary>
    public const string LegacyFullscreenHideKey = "fullscreen_hide";

    /// <summary>
    /// 列定义：前六项为原有监控列（满列基准的来源），后四项为默认隐藏的可选列
    /// （音量、亮度、蓝牙、Wi-Fi）。Width 是该列的参考宽度，实际渲染宽度为 Width + ColumnGap，
    /// 各列并不等宽（网速要同时放下下行与上行两个读数）。
    /// </summary>
    public static readonly (string Key, string Label, double Width)[] AllColumns =
    [
        ("cpu", "CPU", 66),
        ("mem", "内存", 66),
        ("gpu", "GPU", 88),
        ("disk", "磁盘", 66),
        ("bat", "电池", 86),
        ("net", "网速", 132),
        ("vol", "音量", 66),
        ("bri", "亮度", 66),
        ("bt", "蓝牙", 66),
        ("wifi", "Wi-Fi", 66),
    ];

    /// <summary>
    /// 原六列满列基准的宽度总和：以 AllColumns 前 MaxColumns 项为唯一来源推导，
    /// 不再手抄一份数字，避免调整列宽时两处漂移。新增可选列不参与。
    /// </summary>
    private static readonly double ReferenceColumnWidthSum =
        AllColumns.Take(MaxColumns).Sum(column => column.Width);

    /// <summary>
    /// 某列实际占据的宽度：参考列宽 + 列间距。各列参考宽度并不相同（网速列更宽），
    /// 列与列之间不再另设间隙，间距由宽度本身承担。
    /// </summary>
    public static double ColumnSpan(double referenceWidth) => referenceWidth + ColumnGap;

    /// <summary>按可见列的实际宽度合计（已含列间距）计算灵动岛总宽。</summary>
    public static double StripWidth(double columnsSpan)
        => PadLeft + columnsSpan + GearWidth + PadRight;

    /// <summary>
    /// 满列（6 列上限）时的灵动岛宽度：缩放 Fit 与轮换图裁剪都以这个宽度为基准，不随监控项开关变化。
    /// 由前六项参考列宽加列间距推导（698），与实际渲染的列宽合计一致。
    /// </summary>
    public static double FullStripWidth => StripWidth(ReferenceColumnWidthSum + MaxColumns * ColumnGap);
}

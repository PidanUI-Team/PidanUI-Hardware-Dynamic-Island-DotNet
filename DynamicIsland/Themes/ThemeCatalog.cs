using DynamicIsland.Models;
using MonitorModule.Models;

namespace DynamicIsland.Themes;

/// <summary>
/// 主题色表：前四套逐值搬运自 Python 版，其余为补充主题。
/// 全部 ThemePalette 集中在一个有序字典里，键、下拉顺序、配置校验与查找共用同一份数据。
/// </summary>
public static class ThemeCatalog
{
    private static readonly IReadOnlyDictionary<string, ThemePalette> Catalog =
        new Dictionary<string, ThemePalette>(StringComparer.Ordinal)
    {
        ["dark"] = new ThemePalette(
            "dark", "深色",
            "#181F2A", "#0C1117", "#252D3A", "#323C4C",
            "#2B3547", "#EDF1F7", "#78849A", "#222B38", "#161B24", "#2A3342",
            new Dictionary<MetricKind, string>
            {
                [MetricKind.Cpu] = "#4E9BFF", [MetricKind.Memory] = "#3FD6C4",
                [MetricKind.Gpu] = "#6FE39A", [MetricKind.Disk] = "#FFB25C",
                [MetricKind.Network] = "#B98BFF", [MetricKind.Battery] = "#FF7E9E",
                [MetricKind.Volume] = "#79C7FF", [MetricKind.Brightness] = "#FFD166",
                [MetricKind.Bluetooth] = "#6B8CFF", [MetricKind.Wifi] = "#4ADEB2",
            },
            "#4E9BFF", "#FFB25C", "#FF5D5D",
            "#141A24", "#2A3445", "#242D3C", "#303B4E",
            "#4E9BFF", "#FFFFFF", "#94A2B8",
            "#3A2027", "#5A2A33", "#FF8A8A",
            "#2B3547", "#8C97AC", 1.2),

        ["pink"] = new ThemePalette(
            "pink", "粉白",
            "#FFF7FA", "#FBDFE9", "#EDB6CC", "#FFFFFF",
            "#F3D2DE", "#5B4551", "#A98C9B", "#F4DCE5", "#FFFFFF", "#FCE4EE",
            new Dictionary<MetricKind, string>
            {
                [MetricKind.Cpu] = "#F06A93", [MetricKind.Memory] = "#28B7AC",
                [MetricKind.Gpu] = "#5FBF63", [MetricKind.Disk] = "#E39B2A",
                [MetricKind.Network] = "#8C6FE3", [MetricKind.Battery] = "#3F8AE6",
                [MetricKind.Volume] = "#4F9BE0", [MetricKind.Brightness] = "#D9A42B",
                [MetricKind.Bluetooth] = "#7B79E8", [MetricKind.Wifi] = "#2FB6A8",
            },
            "#FF8FB1", "#FFC44D", "#F2607A",
            "#FFFFFF", "#F0C8D8", "#FDF0F5", "#F2D2DF",
            "#FF7FA8", "#FFFFFF", "#B98FA0",
            "#FCE7EC", "#F2C6D0", "#D45C6E",
            "#F1D4DF", "#DB9FB3", 1.8),

        ["snow"] = new ThemePalette(
            "snow", "冷白",
            "#FFFFFF", "#E8EEF6", "#C7D6E6", "#FFFFFF",
            "#DDE6F1", "#2E3A4B", "#8A96A8", "#E6EDF5", "#FFFFFF", "#EEF4FB",
            new Dictionary<MetricKind, string>
            {
                [MetricKind.Cpu] = "#4E9BFF", [MetricKind.Memory] = "#2FBFB4",
                [MetricKind.Gpu] = "#5EC47A", [MetricKind.Disk] = "#E8A13C",
                [MetricKind.Network] = "#8E7BEA", [MetricKind.Battery] = "#E86A87",
                [MetricKind.Volume] = "#3B82F6", [MetricKind.Brightness] = "#C9901D",
                [MetricKind.Bluetooth] = "#7C6FF0", [MetricKind.Wifi] = "#27B6A4",
            },
            "#4E9BFF", "#E8A13C", "#E8556B",
            "#FFFFFF", "#D5E1EF", "#F3F8FE", "#DCE6F2",
            "#4E9BFF", "#FFFFFF", "#8090A6",
            "#FCEEF0", "#F3CBD2", "#C9505F",
            "#DDE7F2", "#9FB0C6", 1.8),

        ["mint"] = new ThemePalette(
            "mint", "薄荷",
            "#F3FCF8", "#D8F2E7", "#A9DCC5", "#FFFFFF",
            "#D2EBE0", "#2C4A3E", "#7FA396", "#E0F1E9", "#FFFFFF", "#E6F7EF",
            new Dictionary<MetricKind, string>
            {
                [MetricKind.Cpu] = "#DC6280", [MetricKind.Memory] = "#17AE97",
                [MetricKind.Gpu] = "#4FB264", [MetricKind.Disk] = "#DB9526",
                [MetricKind.Network] = "#7A6BD6", [MetricKind.Battery] = "#3285C8",
                [MetricKind.Volume] = "#2E8FD6", [MetricKind.Brightness] = "#D3A022",
                [MetricKind.Bluetooth] = "#6E62D0", [MetricKind.Wifi] = "#1BA089",
            },
            "#3FD6C4", "#F2B24F", "#F0605F",
            "#FFFFFF", "#BFE4D3", "#EFFBF5", "#CFEADD",
            "#2FC2A6", "#FFFFFF", "#7FA99A",
            "#FCEBEC", "#F2C9CD", "#CC5A64",
            "#D8F0E6", "#9CC7B7", 1.8),

        // 暖色浅色：补足前三套浅色都偏冷/偏粉的空缺，深棕正文在米色底上对比充足。
        ["warm"] = new ThemePalette(
            "warm", "暖砂",
            "#FCF7EF", "#F0E3D2", "#E0CFB8", "#FFFFFF",
            "#EBDFCC", "#4A3B2E", "#7A6753", "#EFE4D4", "#FFFFFF", "#F7EBDC",
            new Dictionary<MetricKind, string>
            {
                [MetricKind.Cpu] = "#B55138", [MetricKind.Memory] = "#2A8F82",
                [MetricKind.Gpu] = "#5F8F45", [MetricKind.Disk] = "#B4771F",
                [MetricKind.Network] = "#7A5FAE", [MetricKind.Battery] = "#B04E6E",
                [MetricKind.Volume] = "#3379A8", [MetricKind.Brightness] = "#B0861F",
                [MetricKind.Bluetooth] = "#5F66BC", [MetricKind.Wifi] = "#298C78",
            },
            "#3E8A5E", "#C08A26", "#B4453A",
            "#FFFDF8", "#E6D6C0", "#FBF3E6", "#E8D9C4",
            "#B55138", "#FFFFFF", "#7A6753",
            "#F8E4DE", "#E7C3B8", "#A83F32",
            "#E6D6C0", "#9C8A76", 1.8),

        // 低饱和灰调：整体压掉彩度，适合长时间盯盘；强调色仍保留可区分的色相。
        ["morandi"] = new ThemePalette(
            "morandi", "莫兰迪",
            "#F4F3F0", "#E4E2DC", "#D2CFC7", "#FFFFFF",
            "#DBD8D0", "#46443F", "#74706A", "#E3E0D9", "#FAF9F7", "#EEECE6",
            new Dictionary<MetricKind, string>
            {
                [MetricKind.Cpu] = "#A56A5E", [MetricKind.Memory] = "#5F8F8B",
                [MetricKind.Gpu] = "#748F62", [MetricKind.Disk] = "#A98248",
                [MetricKind.Network] = "#8278A0", [MetricKind.Battery] = "#A06E7A",
                [MetricKind.Volume] = "#64859C", [MetricKind.Brightness] = "#A08A4E",
                [MetricKind.Bluetooth] = "#767CA0", [MetricKind.Wifi] = "#5F9084",
            },
            "#748F62", "#A98248", "#A56A5E",
            "#FBFAF8", "#D8D5CD", "#F0EEE9", "#DCD9D1",
            "#748F62", "#FFFFFF", "#7A766E",
            "#F6E9E6", "#E3CFC9", "#9E5B50",
            "#D8D5CD", "#A39F96", 1.8),

        // 纯黑：贴近 OLED 黑色，边框只留一档灰，避免整条发灰。
        ["obsidian"] = new ThemePalette(
            "obsidian", "曜石",
            "#101014", "#050506", "#26262C", "#1A1A1F",
            "#1F1F25", "#F3F4F6", "#9A9CA6", "#1C1C22", "#141418", "#23232A",
            new Dictionary<MetricKind, string>
            {
                [MetricKind.Cpu] = "#3B82F6", [MetricKind.Memory] = "#22D3EE",
                [MetricKind.Gpu] = "#A3E635", [MetricKind.Disk] = "#FBBF24",
                [MetricKind.Network] = "#C084FC", [MetricKind.Battery] = "#FB7185",
                [MetricKind.Volume] = "#60A5FA", [MetricKind.Brightness] = "#FACC15",
                [MetricKind.Bluetooth] = "#818CF8", [MetricKind.Wifi] = "#34D399",
            },
            "#22C55E", "#F59E0B", "#EF4444",
            "#0C0C0F", "#26262C", "#15151A", "#2A2A31",
            "#3B82F6", "#FFFFFF", "#A1A3AC",
            "#2A1417", "#4C2227", "#FCA5A5",
            "#1F1F25", "#A1A3AC", 1.2),

        // 靛紫深色：与海军蓝深色拉开色相，做第二套深色选择。
        ["midnight"] = new ThemePalette(
            "midnight", "午夜紫",
            "#1B1733", "#0B0918", "#322B52", "#443B6B",
            "#2A2445", "#EFEAFE", "#A39BC9", "#241F3C", "#17132B", "#2C2450",
            new Dictionary<MetricKind, string>
            {
                [MetricKind.Cpu] = "#8B5CF6", [MetricKind.Memory] = "#22D3EE",
                [MetricKind.Gpu] = "#34D399", [MetricKind.Disk] = "#FBBF24",
                [MetricKind.Network] = "#F472B6", [MetricKind.Battery] = "#FB7185",
                [MetricKind.Volume] = "#60A5FA", [MetricKind.Brightness] = "#FCD34D",
                [MetricKind.Bluetooth] = "#A78BFA", [MetricKind.Wifi] = "#2DD4BF",
            },
            "#34D399", "#FBBF24", "#FB7185",
            "#141026", "#2E2750", "#1C1734", "#352D5C",
            "#8B5CF6", "#FFFFFF", "#B3ABD6",
            "#2B1526", "#4E2745", "#F9A8D4",
            "#2A2445", "#B3ABD6", 1.4),

        // 墨绿深色：薄荷是浅绿，这里补深绿；亮度压低，夜间更省眼。
        ["forest"] = new ThemePalette(
            "forest", "森林",
            "#12211B", "#07110D", "#233A30", "#2F4D40",
            "#1C3028", "#E6F3EB", "#8FB3A2", "#1A2B23", "#0F1C16", "#1D3329",
            new Dictionary<MetricKind, string>
            {
                [MetricKind.Cpu] = "#34D399", [MetricKind.Memory] = "#22D3EE",
                [MetricKind.Gpu] = "#A3E635", [MetricKind.Disk] = "#F59E0B",
                [MetricKind.Network] = "#818CF8", [MetricKind.Battery] = "#F472B6",
                [MetricKind.Volume] = "#38BDF8", [MetricKind.Brightness] = "#FACC15",
                [MetricKind.Bluetooth] = "#A78BFA", [MetricKind.Wifi] = "#2DD4BF",
            },
            "#22C55E", "#F59E0B", "#EF4444",
            "#0C1813", "#24382E", "#13231C", "#2B4436",
            "#10B981", "#04231A", "#9CC2B0",
            "#2A1717", "#4A2626", "#FCA5A5",
            "#1C3028", "#9CC2B0", 1.3),

        // 高对比：黑白黄三色，所有监控列共用同一个黄色强调色，
        // 靠列标签区分监控项而不依赖颜色，低视力下也不会出现低对比的彩色读数。
        ["contrast"] = new ThemePalette(
            "contrast", "高对比度",
            "#000000", "#000000", "#FFFFFF", "#FFFFFF",
            "#333333", "#FFFFFF", "#E0E0E0", "#4D4D4D", "#000000", "#333333",
            new Dictionary<MetricKind, string>
            {
                [MetricKind.Cpu] = "#FFD400", [MetricKind.Memory] = "#FFD400",
                [MetricKind.Gpu] = "#FFD400", [MetricKind.Disk] = "#FFD400",
                [MetricKind.Network] = "#FFD400", [MetricKind.Battery] = "#FFD400",
                [MetricKind.Volume] = "#FFD400", [MetricKind.Brightness] = "#FFD400",
                [MetricKind.Bluetooth] = "#FFD400", [MetricKind.Wifi] = "#FFD400",
            },
            "#FFFFFF", "#FFD400", "#FF4D4D",
            "#000000", "#FFFFFF", "#1A1A1A", "#B3B3B3",
            "#FFD400", "#000000", "#E0E0E0",
            "#330000", "#FF5C5C", "#FFB3B3",
            "#4D4D4D", "#FFFFFF", 2.4),
    };

    /// <summary>默认主题；主题被图片背景锁定时也回退到这一套。</summary>
    public static ThemePalette Dark => Catalog["dark"];

    /// <summary>下拉顺序与配置校验的唯一来源；顺序即字典插入顺序，浅色在前、深色在后、高对比收尾。</summary>
    public static readonly string[] Keys = [.. Catalog.Keys];

    public static ThemePalette Get(string key) =>
        Catalog.TryGetValue(key, out ThemePalette? palette) ? palette : Dark;
}

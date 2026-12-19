using DynamicIsland.Models;
using MonitorModule.Models;

namespace DynamicIsland.Themes;

/// <summary>四套主题色表，逐值搬运自 Python 版 THEMES。</summary>
public static class ThemeCatalog
{
    public static readonly string[] Keys = ["dark", "pink", "snow", "mint"];

    public static readonly ThemePalette Dark = new(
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
        "#2B3547", "#8C97AC", 1.2);

    public static readonly ThemePalette Pink = new(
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
        "#F1D4DF", "#DB9FB3", 1.8);

    public static readonly ThemePalette Snow = new(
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
        "#DDE7F2", "#9FB0C6", 1.8);

    public static readonly ThemePalette Mint = new(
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
        "#D8F0E6", "#9CC7B7", 1.8);

    public static ThemePalette Get(string key) => key switch
    {
        "pink" => Pink,
        "snow" => Snow,
        "mint" => Mint,
        _ => Dark,
    };
}

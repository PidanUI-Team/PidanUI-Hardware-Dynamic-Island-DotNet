#pragma once

namespace MonitorModule
{
namespace Models
{
    /// <summary>
    /// 胶囊上可用的监控指标列。数值顺序与 C# 版 MetricKind 完全一致，
    /// 配置里存的是名字而不是数值，但保持同序可避免任何按序走的代码行为漂移。
    /// </summary>
    public enum class MetricKind
    {
        Cpu,
        Memory,
        Gpu,
        Disk,
        Battery,
        Network,
        /// <summary>系统主音量（0~1）。</summary>
        Volume,
        /// <summary>屏幕亮度（0~1）；无亮度调节设备时不可用。</summary>
        Brightness,
        /// <summary>蓝牙无线电开关状态；无蓝牙硬件时不可用。</summary>
        Bluetooth,
        /// <summary>Wi-Fi 无线电开关状态；无无线网卡时不可用。</summary>
        Wifi,
    };
}
}

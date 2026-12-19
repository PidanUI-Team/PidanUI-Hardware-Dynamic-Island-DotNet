#pragma once

// 纯原生接口：managed 编译单元只 include 本头文件，不接触 Windows SDK，
// 避免 /clr 下把 windows.h 拉进托管代码带来的宏与类型冲突。
#include <string>
#include <vector>

namespace monitor
{
namespace native
{
    struct CpuTimes
    {
        unsigned long long Idle = 0;
        unsigned long long Total = 0;
    };

    bool ReadCpuTimes(CpuTimes& times);
    double ReadMemoryUsage();
    double ReadDiskUsage();

    struct BatteryReading
    {
        bool HasValue = false;
        float Percent = 0.0f;
        bool Charging = false;
    };

    BatteryReading ReadBattery();

    /// <summary>累计收发字节；过滤掉回环/隧道/虚拟网卡，与 C# 版口径一致。</summary>
    bool ReadNetworkTotals(unsigned long long& received, unsigned long long& sent);

    bool HasRenderEndpoint();
    double ReadMasterVolume();
    void ResetAudioEndpoint();

    struct GpuReading
    {
        bool Available = false;
        // 每个索引对应 DXGI 适配器目录顺序；HasValue 为 0 表示该拍没有该卡的引擎实例。
        std::vector<double> Values;
        std::vector<unsigned char> HasValue;
    };

    GpuReading ReadGpuUtilizations();
    std::vector<std::wstring> GetHardwareAdapterNames();

    /// <summary>DXGI 不可用时的回退：按显示类设备键枚举 DriverDesc，顺序可能与占用率数组不一致。</summary>
    std::vector<std::wstring> ReadGpuNamesFromRegistry();
    std::wstring ReadCpuName();
    void ResetNativeCaches();
}
}

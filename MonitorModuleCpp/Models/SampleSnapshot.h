#pragma once

#include "MetricKind.h"

using namespace System;
using namespace System::Collections::Generic;

namespace MonitorModule
{
namespace Models
{
    /// <summary>一次采样的完整快照；事件参数与 GetSnapshot 复用同一类型。</summary>
    public ref class SampleSnapshot sealed
    {
    public:
        SampleSnapshot(
            DateTimeOffset at,
            double cpuUsage,
            double memoryUsage,
            double diskUsage,
            IReadOnlyList<Nullable<double>>^ gpuUsages,
            Nullable<float> batteryPercent,
            bool isCharging,
            double networkDownloadBytesPerSecond,
            double networkUploadBytesPerSecond,
            TimeSpan uptime)
        {
            _at = at;
            _cpuUsage = cpuUsage;
            _memoryUsage = memoryUsage;
            _diskUsage = diskUsage;
            _gpuUsages = gpuUsages != nullptr ? gpuUsages : gcnew List<Nullable<double>>();
            _batteryPercent = batteryPercent;
            _isCharging = isCharging;
            _networkDown = networkDownloadBytesPerSecond;
            _networkUp = networkUploadBytesPerSecond;
            _uptime = uptime;
        }

        property DateTimeOffset At { DateTimeOffset get() { return _at; } }
        property double CpuUsage { double get() { return _cpuUsage; } }
        property double MemoryUsage { double get() { return _memoryUsage; } }
        property double DiskUsage { double get() { return _diskUsage; } }
        property IReadOnlyList<Nullable<double>>^ GpuUsages { IReadOnlyList<Nullable<double>>^ get() { return _gpuUsages; } }
        property Nullable<float> BatteryPercent { Nullable<float> get() { return _batteryPercent; } }
        property bool IsCharging { bool get() { return _isCharging; } }
        property double NetworkDownloadBytesPerSecond { double get() { return _networkDown; } }
        property double NetworkUploadBytesPerSecond { double get() { return _networkUp; } }
        property TimeSpan Uptime { TimeSpan get() { return _uptime; } }

        /// <summary>
        /// 各适配器利用率的最大值。全部为 null 表示该拍没有可用数据，必须返回 null 让界面显示 “—”，
        /// 不能退化成 0% 把“计数器失效”当成“显卡空闲”。
        /// </summary>
        property Nullable<double> MaxGpuUsage
        {
            Nullable<double> get()
            {
                if (_gpuUsages->Count == 0)
                {
                    return Nullable<double>();
                }

                Nullable<double> max;
                for each (Nullable<double> value in _gpuUsages)
                {
                    if (value.HasValue && (!max.HasValue || value.Value > max.Value))
                    {
                        max = value;
                    }
                }

                return max;
            }
        }

    private:
        DateTimeOffset _at;
        double _cpuUsage;
        double _memoryUsage;
        double _diskUsage;
        IReadOnlyList<Nullable<double>>^ _gpuUsages;
        Nullable<float> _batteryPercent;
        bool _isCharging;
        double _networkDown;
        double _networkUp;
        TimeSpan _uptime;
    };

    public ref class SampleUpdatedEventArgs sealed : System::EventArgs
    {
    public:
        SampleUpdatedEventArgs(SampleSnapshot^ snapshot)
        {
            Snapshot = snapshot;
        }

        property SampleSnapshot^ Snapshot;
    };

    public ref class MonitorFaultedEventArgs sealed : System::EventArgs
    {
    public:
        MonitorFaultedEventArgs(String^ source, Exception^ error)
        {
            Source = source;
            Error = error;
        }

        property String^ Source;
        property Exception^ Error;
    };
}
}

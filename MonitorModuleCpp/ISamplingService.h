#pragma once

#include "Models/SampleSnapshot.h"

using namespace System;
using namespace System::Collections::Generic;
using namespace MonitorModule::Models;

namespace MonitorModule
{
    /// <summary>
    /// 采样服务契约：事件推送供界面订阅，拉取接口供首帧与手动诊断使用。
    /// 与 C# 版逐成员对齐，便于主程序直接切换引用而不改界面代码。
    /// </summary>
    public interface class ISamplingService : System::IDisposable
    {
        event EventHandler<SampleUpdatedEventArgs^>^ SampleUpdated;
        event EventHandler<MonitorFaultedEventArgs^>^ MonitorFaulted;

        /// <summary>硬件能力探测结果变化时触发，可能来自后台线程，订阅方需自行切回界面线程。</summary>
        event EventHandler^ AvailabilityChanged;

        /// <summary>采样周期，1~5 秒；超出范围钳到 1 秒。</summary>
        property TimeSpan Interval { TimeSpan get(); void set(TimeSpan value); }

        /// <summary>当前参与监控的指标集合；不在集合内的指标不会被采集。</summary>
        property IReadOnlySet<MetricKind>^ EnabledMetrics { IReadOnlySet<MetricKind>^ get(); }

        void SetEnabledMetrics(IEnumerable<MetricKind>^ metrics);
        void ResetClock();
        SampleSnapshot^ GetSnapshot();
        SampleSnapshot^ CollectOnce();

        double GetCpuUsage();
        double GetMemoryUsage();
        double GetDiskUsage();
        IReadOnlyList<Nullable<double>>^ GetGpuUsages();
        Nullable<double> GetMaxGpuUsage();

        /// <summary>曾经采到有效占用率的 GPU 索引（升序、单调累积）。</summary>
        property IReadOnlyList<int>^ ActiveGpuIndices { IReadOnlyList<int>^ get(); }

        /// <summary>有效 GPU 集合的修订号；新增有效索引时自增。</summary>
        property int GpuActiveRevision { int get(); }

        ValueTuple<Nullable<float>, bool> GetBattery();
        ValueTuple<double, double> GetNetworkRate();

        bool IsMetricAvailable(MetricKind kind);

        double GetVolume();
        Nullable<double> GetBrightness();
        Nullable<bool> GetBluetoothOn();
        Nullable<bool> GetWifiOn();

        property bool IsFrozen { bool get(); }

        void Freeze();
        void Resume();
        void Start();
        void Stop();
    };
}

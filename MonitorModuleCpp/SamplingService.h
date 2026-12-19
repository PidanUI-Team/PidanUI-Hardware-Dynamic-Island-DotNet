#pragma once

#include "ISamplingService.h"

using namespace System;
using namespace System::Collections::Generic;
using namespace System::Threading;
using namespace MonitorModule::Models;

namespace MonitorModule
{
namespace Impl
{
    /// <summary>一次后台循环的句柄：停止信号与线程分开持有，便于锁外等待退出。</summary>
    ref class WorkerHandle sealed
    {
    public:
        ManualResetEvent^ Stop;
        Thread^ Thread;
    };
}

/// <summary>
/// 采样服务（C++/CLI 试验实现）：后台线程按周期采集，托管层只做数据搬运，
/// 所有 Win32/COM/PDH 调用落在 NativeMetrics.cpp 的原生代码里。
/// 与 C# 版共享同一套冻结/可用性语义，可 drop-in 替换。
/// </summary>
public ref class SamplingService sealed : ISamplingService
{
public:
    SamplingService();
    ~SamplingService();
    !SamplingService();

    virtual event EventHandler<SampleUpdatedEventArgs^>^ SampleUpdated;
    virtual event EventHandler<MonitorFaultedEventArgs^>^ MonitorFaulted;
    virtual event EventHandler^ AvailabilityChanged;

    virtual property TimeSpan Interval
    {
        TimeSpan get();
        void set(TimeSpan value);
    }

    virtual property IReadOnlySet<MetricKind>^ EnabledMetrics
    {
        IReadOnlySet<MetricKind>^ get();
    }

    virtual void SetEnabledMetrics(IEnumerable<MetricKind>^ metrics);
    virtual void ResetClock();
    virtual SampleSnapshot^ GetSnapshot();
    virtual SampleSnapshot^ CollectOnce();
    virtual double GetCpuUsage();
    virtual double GetMemoryUsage();
    virtual double GetDiskUsage();
    virtual IReadOnlyList<Nullable<double>>^ GetGpuUsages();
    virtual Nullable<double> GetMaxGpuUsage();

    virtual property IReadOnlyList<int>^ ActiveGpuIndices
    {
        IReadOnlyList<int>^ get();
    }

    virtual property int GpuActiveRevision
    {
        int get();
    }

    virtual ValueTuple<Nullable<float>, bool> GetBattery();
    virtual ValueTuple<double, double> GetNetworkRate();
    virtual bool IsMetricAvailable(MetricKind kind);
    virtual double GetVolume();
    virtual Nullable<double> GetBrightness();
    virtual Nullable<bool> GetBluetoothOn();
    virtual Nullable<bool> GetWifiOn();

    virtual property bool IsFrozen
    {
        bool get();
    }

    virtual void Freeze();
    virtual void Resume();
    virtual void Start();
    virtual void Stop();

private:
    void ThrowIfDisposed();
    void StartCore();
    Impl::WorkerHandle^ StopCore();
    void WaitForWorker(Impl::WorkerHandle^ handle);
    void WorkerLoop(Object^ state);
    SampleSnapshot^ CollectCore();
    SampleSnapshot^ CollectCoreUnderGate();
    void PublishSnapshot(SampleSnapshot^ snapshot);
    void ResetDifferentialBaselines();
    void RefreshAvailabilityIfDue();
    bool TryEnterCollect();
    void ExitCollect();

    System::Object^ _gate;
    System::Object^ _valueGate;
    System::Object^ _publishGate;
    Impl::WorkerHandle^ _worker;

    TimeSpan _interval;
    bool _frozen;
    bool _frozenWasRunning;
    bool _disposed;
    int _inCollect;

    HashSet<MetricKind>^ _enabledMetrics;
    SampleSnapshot^ _last;

    double _cpuUsage;
    double _memoryUsage;
    double _diskUsage;
    List<Nullable<double>>^ _gpuUsages;
    HashSet<int>^ _activeGpuIndices;
    int _gpuActiveRevision;
    Nullable<float> _batteryPercent;
    bool _isCharging;
    double _networkDown;
    double _networkUp;
    double _volume;
    Nullable<double> _brightness;
    Nullable<bool> _bluetoothOn;
    Nullable<bool> _wifiOn;

    // 音量端点可用性：探测成功前按“可用”处理，避免一次失败把功能永久藏起来。
    bool _volumeKnown;
    bool _volumeAvailable;
    unsigned long long _volumeNextProbeTick;

    // 差分基准（CPU / 网速）：冻结或关闭指标时必须清空，否则恢复后第一拍会出现跨越时长的尖峰。
    bool _hasCpuPrevious;
    unsigned long long _cpuPreviousIdle;
    unsigned long long _cpuPreviousTotal;
    bool _hasNetworkPrevious;
    unsigned long long _networkPreviousRx;
    unsigned long long _networkPreviousTx;
    unsigned long long _networkPreviousTick;
};
}

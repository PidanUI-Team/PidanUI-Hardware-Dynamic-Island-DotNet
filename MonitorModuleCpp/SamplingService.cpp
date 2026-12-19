#include "SamplingService.h"

// 这两个类型全部是头文件实现，必须由某个编译单元显式 include 才会生成元数据与代码。
#include "DeviceInfoService.h"
#include "GpuCatalog.h"
#include "Native/NativeMetrics.h"

using namespace System;
using namespace System::Collections::Generic;
using namespace System::Threading;
using namespace MonitorModule::Models;

namespace MonitorModule
{
    namespace
    {
        double Clamp01(double value)
        {
            if (value < 0.0)
            {
                return 0.0;
            }

            if (value > 1.0)
            {
                return 1.0;
            }

            return value;
        }

        unsigned long long CurrentTick()
        {
            return static_cast<unsigned long long>(Environment::TickCount64);
        }
    }

    SamplingService::SamplingService()
    {
        _gate = gcnew Object();
        _valueGate = gcnew Object();
        _publishGate = gcnew Object();
        _interval = TimeSpan::FromSeconds(1.0);

        _enabledMetrics = gcnew HashSet<MetricKind>();
        for (int i = 0; i <= static_cast<int>(MetricKind::Wifi); ++i)
        {
            _enabledMetrics->Add(static_cast<MetricKind>(i));
        }

        _gpuUsages = gcnew List<Nullable<double>>();
        _activeGpuIndices = gcnew HashSet<int>();
        _volumeNextProbeTick = 0;

        // 首帧只取电池这类廉价指标：界面初始化要靠它判断有没有电池。
        // 音量端点探测推迟到后台线程（RefreshAvailabilityIfDue），否则构造会卡在启动线程上。
        HashSet<MetricKind>^ allMetrics = _enabledMetrics;
        HashSet<MetricKind>^ onlyBattery = gcnew HashSet<MetricKind>();
        onlyBattery->Add(MetricKind::Battery);
        try
        {
            _enabledMetrics = onlyBattery;
            try
            {
                _last = CollectCore();
            }
            finally
            {
                _enabledMetrics = allMetrics;
            }
        }
        catch (Exception^)
        {
            // 采集失败不阻断启动，后续 tick 会重试。
            _enabledMetrics = allMetrics;
        }
    }

    SamplingService::~SamplingService()
    {
        Impl::WorkerHandle^ handle = nullptr;
        Monitor::Enter(_gate);
        try
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            handle = StopCore();
        }
        finally
        {
            Monitor::Exit(_gate);
        }

        // 等后台循环真正退出后再释放共享资源；等待放在锁外，不阻塞其它调用方。
        WaitForWorker(handle);
        monitor::native::ResetNativeCaches();
        GC::SuppressFinalize(this);
    }

    SamplingService::!SamplingService()
    {
        // 托管资源由 Dispose 负责；原生缓存是进程级静态状态，兜底清一次。
        monitor::native::ResetNativeCaches();
    }

    void SamplingService::ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw gcnew ObjectDisposedException("SamplingService");
        }
    }

    TimeSpan SamplingService::Interval::get()
    {
        Monitor::Enter(_gate);
        try
        {
            return _interval;
        }
        finally
        {
            Monitor::Exit(_gate);
        }
    }

    void SamplingService::Interval::set(TimeSpan value)
    {
        // 先停旧循环并等待它真正退出，再起新循环，避免新旧两个定时器短时并存重复采样。
        Impl::WorkerHandle^ worker = nullptr;
        bool wasRunning = false;
        Monitor::Enter(_gate);
        try
        {
            ThrowIfDisposed();
            wasRunning = _worker != nullptr;
            if (wasRunning)
            {
                worker = StopCore();
            }

            _interval = TimeSpan::Compare(value, TimeSpan::FromSeconds(1.0)) < 0
                || TimeSpan::Compare(value, TimeSpan::FromSeconds(5.0)) > 0
                ? TimeSpan::FromSeconds(1.0)
                : value;
        }
        finally
        {
            Monitor::Exit(_gate);
        }

        if (!wasRunning)
        {
            return;
        }

        WaitForWorker(worker);
        Monitor::Enter(_gate);
        try
        {
            ThrowIfDisposed();
            // 等待期间可能被冻结或停止：只在其仍处于运行态时重新拉起。
            if (!_frozen && _worker == nullptr)
            {
                StartCore();
            }
        }
        finally
        {
            Monitor::Exit(_gate);
        }
    }

    IReadOnlySet<MetricKind>^ SamplingService::EnabledMetrics::get()
    {
        Monitor::Enter(_valueGate);
        try
        {
            return gcnew HashSet<MetricKind>(_enabledMetrics);
        }
        finally
        {
            Monitor::Exit(_valueGate);
        }
    }

    void SamplingService::SetEnabledMetrics(IEnumerable<MetricKind>^ metrics)
    {
        Monitor::Enter(_gate);
        try
        {
            ThrowIfDisposed();
        }
        finally
        {
            Monitor::Exit(_gate);
        }

        HashSet<MetricKind>^ enabled = gcnew HashSet<MetricKind>();
        if (metrics != nullptr)
        {
            for each (MetricKind kind in metrics)
            {
                enabled->Add(kind);
            }
        }

        bool changed = false;
        Monitor::Enter(_valueGate);
        try
        {
            changed = !_enabledMetrics->SetEquals(enabled);
            _enabledMetrics = enabled;
            // 关闭差分指标时清空基准，重新启用后不会出现跨越关闭时长的尖峰。
            if (!enabled->Contains(MetricKind::Cpu))
            {
                _hasCpuPrevious = false;
            }

            if (!enabled->Contains(MetricKind::Network))
            {
                _hasNetworkPrevious = false;
            }
        }
        finally
        {
            Monitor::Exit(_valueGate);
        }

        // 列增减后重启时钟：新列从整拍起点开始计数，避免各列刷新节拍不一致。
        if (changed)
        {
            ResetClock();
        }
    }

    void SamplingService::ResetClock()
    {
        Impl::WorkerHandle^ worker = nullptr;
        Monitor::Enter(_gate);
        try
        {
            ThrowIfDisposed();

            // 冻结期间只重置差分基准：绝不在冻结状态下把后台循环重新拉起来。
            if (_frozen)
            {
                ResetDifferentialBaselines();
                return;
            }

            if (_worker == nullptr)
            {
                return;
            }

            worker = StopCore();
        }
        finally
        {
            Monitor::Exit(_gate);
        }

        // 等待放在锁外，避免阻塞 UI 线程；也避免新旧两个循环同时推进差分基准。
        WaitForWorker(worker);
        Monitor::Enter(_gate);
        try
        {
            ThrowIfDisposed();
            if (!_frozen && _worker == nullptr)
            {
                StartCore();
            }
        }
        finally
        {
            Monitor::Exit(_gate);
        }
    }

    SampleSnapshot^ SamplingService::GetSnapshot()
    {
        SampleSnapshot^ snapshot = _last;
        if (snapshot == nullptr)
        {
            throw gcnew InvalidOperationException("采样尚未初始化。");
        }

        return snapshot;
    }

    SampleSnapshot^ SamplingService::CollectOnce()
    {
        Monitor::Enter(_gate);
        try
        {
            ThrowIfDisposed();

            // 冻结期间禁止主动采集，否则界面会拿到“冻结之后”的新数值。
            if (_frozen && _last != nullptr)
            {
                return _last;
            }
        }
        finally
        {
            Monitor::Exit(_gate);
        }

        if (!TryEnterCollect())
        {
            return GetSnapshot();
        }

        try
        {
            return CollectCoreUnderGate();
        }
        finally
        {
            ExitCollect();
        }
    }

    double SamplingService::GetCpuUsage()
    {
        Monitor::Enter(_valueGate);
        try
        {
            return _cpuUsage;
        }
        finally
        {
            Monitor::Exit(_valueGate);
        }
    }

    double SamplingService::GetMemoryUsage()
    {
        Monitor::Enter(_valueGate);
        try
        {
            return _memoryUsage;
        }
        finally
        {
            Monitor::Exit(_valueGate);
        }
    }

    double SamplingService::GetDiskUsage()
    {
        Monitor::Enter(_valueGate);
        try
        {
            return _diskUsage;
        }
        finally
        {
            Monitor::Exit(_valueGate);
        }
    }

    IReadOnlyList<Nullable<double>>^ SamplingService::GetGpuUsages()
    {
        Monitor::Enter(_valueGate);
        try
        {
            return _gpuUsages;
        }
        finally
        {
            Monitor::Exit(_valueGate);
        }
    }

    IReadOnlyList<int>^ SamplingService::ActiveGpuIndices::get()
    {
        Monitor::Enter(_valueGate);
        try
        {
            array<int>^ indices = gcnew array<int>(_activeGpuIndices->Count);
            _activeGpuIndices->CopyTo(indices);
            Array::Sort(indices);
            List<int>^ ordered = gcnew List<int>(indices);
            return ordered;
        }
        finally
        {
            Monitor::Exit(_valueGate);
        }
    }

    int SamplingService::GpuActiveRevision::get()
    {
        Monitor::Enter(_valueGate);
        try
        {
            return _gpuActiveRevision;
        }
        finally
        {
            Monitor::Exit(_valueGate);
        }
    }

    Nullable<double> SamplingService::GetMaxGpuUsage()
    {
        Monitor::Enter(_valueGate);
        try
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
        finally
        {
            Monitor::Exit(_valueGate);
        }
    }

    ValueTuple<Nullable<float>, bool> SamplingService::GetBattery()
    {
        Monitor::Enter(_valueGate);
        try
        {
            return ValueTuple<Nullable<float>, bool>(_batteryPercent, _isCharging);
        }
        finally
        {
            Monitor::Exit(_valueGate);
        }
    }

    ValueTuple<double, double> SamplingService::GetNetworkRate()
    {
        Monitor::Enter(_valueGate);
        try
        {
            return ValueTuple<double, double>(_networkDown, _networkUp);
        }
        finally
        {
            Monitor::Exit(_valueGate);
        }
    }

    bool SamplingService::IsMetricAvailable(MetricKind kind)
    {
        switch (kind)
        {
        case MetricKind::Volume:
        {
            Monitor::Enter(_valueGate);
            try
            {
                // 探测成功前按可用处理：一次失败不应把功能永久藏起来。
                return !_volumeKnown || _volumeAvailable;
            }
            finally
            {
                Monitor::Exit(_valueGate);
            }
        }
        case MetricKind::Brightness:
        case MetricKind::Bluetooth:
        case MetricKind::Wifi:
            // 本试验版尚未移植 WMI 亮度与 WinRT 无线电，直接报不可用让界面隐藏该列。
            return false;
        default:
            return true;
        }
    }

    double SamplingService::GetVolume()
    {
        Monitor::Enter(_valueGate);
        try
        {
            return _volume;
        }
        finally
        {
            Monitor::Exit(_valueGate);
        }
    }

    Nullable<double> SamplingService::GetBrightness()
    {
        Monitor::Enter(_valueGate);
        try
        {
            return _brightness;
        }
        finally
        {
            Monitor::Exit(_valueGate);
        }
    }

    Nullable<bool> SamplingService::GetBluetoothOn()
    {
        Monitor::Enter(_valueGate);
        try
        {
            return _bluetoothOn;
        }
        finally
        {
            Monitor::Exit(_valueGate);
        }
    }

    Nullable<bool> SamplingService::GetWifiOn()
    {
        Monitor::Enter(_valueGate);
        try
        {
            return _wifiOn;
        }
        finally
        {
            Monitor::Exit(_valueGate);
        }
    }

    bool SamplingService::IsFrozen::get()
    {
        Monitor::Enter(_gate);
        try
        {
            return _frozen;
        }
        finally
        {
            Monitor::Exit(_gate);
        }
    }

    void SamplingService::Freeze()
    {
        Impl::WorkerHandle^ worker = nullptr;
        Monitor::Enter(_gate);
        try
        {
            ThrowIfDisposed();
            if (_frozen)
            {
                return;
            }

            // 记录冻结前的运行状态：从未启动的实例被冻结后，恢复时也不能凭空开始采样。
            _frozenWasRunning = _worker != nullptr;
            _frozen = true;
            worker = StopCore();
        }
        finally
        {
            Monitor::Exit(_gate);
        }

        // 等待放在锁外：冻结可能由界面线程触发，不能让后台循环的收尾阻塞 UI。
        WaitForWorker(worker);

        // 与发布临界区同步：即便旧循环刚采完一拍，也保证 Freeze 返回后不会再派发 SampleUpdated。
        Monitor::Enter(_publishGate);
        Monitor::Exit(_publishGate);
    }

    void SamplingService::Resume()
    {
        Monitor::Enter(_gate);
        try
        {
            ThrowIfDisposed();
            if (!_frozen)
            {
                return;
            }

            bool restart = _frozenWasRunning;
            _frozen = false;
            _frozenWasRunning = false;

            // 冻结期间累计的差值没有意义，基准必须清空，恢复后第一拍才不会出现尖峰。
            ResetDifferentialBaselines();

            if (restart && _worker == nullptr)
            {
                StartCore();
            }
        }
        finally
        {
            Monitor::Exit(_gate);
        }
    }

    void SamplingService::Start()
    {
        Monitor::Enter(_gate);
        try
        {
            ThrowIfDisposed();

            // 冻结状态下不允许被 Start 拉起，恢复只能走 Resume。
            if (_worker != nullptr || _frozen)
            {
                return;
            }

            StartCore();
        }
        finally
        {
            Monitor::Exit(_gate);
        }
    }

    void SamplingService::Stop()
    {
        Impl::WorkerHandle^ worker = nullptr;
        Monitor::Enter(_gate);
        try
        {
            worker = StopCore();
        }
        finally
        {
            Monitor::Exit(_gate);
        }

        // 等待放在锁外：停止期间其它线程（例如界面线程）仍可安全读取缓存值。
        WaitForWorker(worker);
    }

    void SamplingService::StartCore()
    {
        Impl::WorkerHandle^ handle = gcnew Impl::WorkerHandle();
        handle->Stop = gcnew ManualResetEvent(false);
        handle->Thread = gcnew Thread(gcnew ParameterizedThreadStart(this, &SamplingService::WorkerLoop));
        handle->Thread->IsBackground = true;
        handle->Thread->Name = "MonitorModuleCpp.SamplingService";
        _worker = handle;
        handle->Thread->Start(handle);
    }

    Impl::WorkerHandle^ SamplingService::StopCore()
    {
        Impl::WorkerHandle^ handle = _worker;
        _worker = nullptr;
        if (handle == nullptr)
        {
            return nullptr;
        }

        try
        {
            handle->Stop->Set();
        }
        catch (ObjectDisposedException^)
        {
            // 已释放：循环必然也已经退出。
        }

        return handle;
    }

    void SamplingService::WaitForWorker(Impl::WorkerHandle^ handle)
    {
        if (handle == nullptr)
        {
            return;
        }

        // 线程可能在等待周期内睡眠，最长等待一拍多一点；超时也不阻塞调用方。
        try
        {
            handle->Thread->Join(2000);
        }
        catch (Exception^)
        {
            // Join 期间的线程状态异常（已结束/已中断）无需处理。
        }

        try
        {
            handle->Stop->Close();
        }
        catch (Exception^)
        {
            // Close 幂等失败可忽略。
        }
    }

    void SamplingService::WorkerLoop(Object^ state)
    {
        Impl::WorkerHandle^ handle = safe_cast<Impl::WorkerHandle^>(state);
        while (true)
        {
            TimeSpan interval;
            Monitor::Enter(_gate);
            try
            {
                interval = _interval;
            }
            finally
            {
                Monitor::Exit(_gate);
            }

            bool stopped = false;
            try
            {
                stopped = handle->Stop->WaitOne(interval);
            }
            catch (ObjectDisposedException^)
            {
                return;
            }

            if (stopped)
            {
                return;
            }

            if (_frozen)
            {
                continue;
            }

            try
            {
                SampleSnapshot^ snapshot = CollectCore();
                PublishSnapshot(snapshot);
                RefreshAvailabilityIfDue();
            }
            catch (Exception^ ex)
            {
                // 采样异常按“监控故障”上报，界面据此提示；循环继续，下一拍重试。
                MonitorFaulted(this, gcnew MonitorFaultedEventArgs("SamplingService", ex));
            }
        }
    }

    bool SamplingService::TryEnterCollect()
    {
        return Interlocked::CompareExchange(_inCollect, 1, 0) == 0;
    }

    void SamplingService::ExitCollect()
    {
        Interlocked::Exchange(_inCollect, 0);
    }

    SampleSnapshot^ SamplingService::CollectCore()
    {
        if (!TryEnterCollect())
        {
            SampleSnapshot^ cached = _last;
            if (cached != nullptr)
            {
                return cached;
            }

            throw gcnew InvalidOperationException("采样被并发占用且缓存尚未就绪。");
        }

        try
        {
            return CollectCoreUnderGate();
        }
        finally
        {
            ExitCollect();
        }
    }

    SampleSnapshot^ SamplingService::CollectCoreUnderGate()
    {
        // 与 SetEnabledMetrics 用同一把锁读取：切换监控项时不会读到“新集合 + 旧差分基准”。
        HashSet<MetricKind>^ enabled;
        Monitor::Enter(_valueGate);
        try
        {
            enabled = _enabledMetrics;
        }
        finally
        {
            Monitor::Exit(_valueGate);
        }

        if (enabled->Contains(MetricKind::Cpu))
        {
            monitor::native::CpuTimes times;
            if (monitor::native::ReadCpuTimes(times))
            {
                double value = 0.0;
                Monitor::Enter(_valueGate);
                try
                {
                    if (_hasCpuPrevious && times.Total > _cpuPreviousTotal)
                    {
                        unsigned long long totalDelta = times.Total - _cpuPreviousTotal;
                        unsigned long long idleDelta = times.Idle >= _cpuPreviousIdle
                            ? times.Idle - _cpuPreviousIdle
                            : 0ULL;
                        if (idleDelta <= totalDelta)
                        {
                            value = 1.0 - static_cast<double>(idleDelta) / static_cast<double>(totalDelta);
                        }
                    }

                    // 首拍没有基准，按 0 处理并落下基线。
                    _cpuPreviousIdle = times.Idle;
                    _cpuPreviousTotal = times.Total;
                    _hasCpuPrevious = true;
                    _cpuUsage = Clamp01(value);
                }
                finally
                {
                    Monitor::Exit(_valueGate);
                }
            }
        }

        if (enabled->Contains(MetricKind::Memory))
        {
            double value = monitor::native::ReadMemoryUsage();
            Monitor::Enter(_valueGate);
            try
            {
                _memoryUsage = Clamp01(value);
            }
            finally
            {
                Monitor::Exit(_valueGate);
            }
        }

        if (enabled->Contains(MetricKind::Disk))
        {
            double value = monitor::native::ReadDiskUsage();
            Monitor::Enter(_valueGate);
            try
            {
                _diskUsage = Clamp01(value);
            }
            finally
            {
                Monitor::Exit(_valueGate);
            }
        }

        // GPU 每拍都查：节流会让 5 秒周期下的显卡读数明显滞后。
        if (enabled->Contains(MetricKind::Gpu))
        {
            monitor::native::GpuReading reading = monitor::native::ReadGpuUtilizations();
            if (reading.Available && !reading.Values.empty())
            {
                List<Nullable<double>>^ usages = gcnew List<Nullable<double>>(static_cast<int>(reading.Values.size()));
                for (size_t i = 0; i < reading.Values.size(); ++i)
                {
                    Nullable<double> value;
                    if (reading.HasValue[i] != 0)
                    {
                        value = Nullable<double>(Clamp01(reading.Values[i]));
                    }

                    usages->Add(value);
                }

                Monitor::Enter(_valueGate);
                try
                {
                    _gpuUsages = usages;
                    // 记录曾给出有效值的卡；空拍（全 null）不新增，也不撤销既有记录。
                    for (int i = 0; i < usages->Count; ++i)
                    {
                        if (usages[i].HasValue && _activeGpuIndices->Add(i))
                        {
                            _gpuActiveRevision++;
                        }
                    }
                }
                finally
                {
                    Monitor::Exit(_valueGate);
                }
            }
        }

        if (enabled->Contains(MetricKind::Battery))
        {
            monitor::native::BatteryReading reading = monitor::native::ReadBattery();
            Monitor::Enter(_valueGate);
            try
            {
                _batteryPercent = reading.HasValue ? Nullable<float>(reading.Percent) : Nullable<float>();
                _isCharging = reading.Charging;
            }
            finally
            {
                Monitor::Exit(_valueGate);
            }
        }

        if (enabled->Contains(MetricKind::Network))
        {
            unsigned long long rx = 0;
            unsigned long long tx = 0;
            if (monitor::native::ReadNetworkTotals(rx, tx))
            {
                unsigned long long now = CurrentTick();
                Monitor::Enter(_valueGate);
                try
                {
                    double down = 0.0;
                    double up = 0.0;
                    if (_hasNetworkPrevious && now > _networkPreviousTick)
                    {
                        double seconds = static_cast<double>(now - _networkPreviousTick) / 1000.0;
                        if (seconds > 0.0)
                        {
                            // 网卡重连/计数器回绕会让差值变负，按 0 处理而不是给出天文数字。
                            down = rx >= _networkPreviousRx
                                ? static_cast<double>(rx - _networkPreviousRx) / seconds
                                : 0.0;
                            up = tx >= _networkPreviousTx
                                ? static_cast<double>(tx - _networkPreviousTx) / seconds
                                : 0.0;
                        }
                    }

                    _networkPreviousRx = rx;
                    _networkPreviousTx = tx;
                    _networkPreviousTick = now;
                    _hasNetworkPrevious = true;
                    _networkDown = down;
                    _networkUp = up;
                }
                finally
                {
                    Monitor::Exit(_valueGate);
                }
            }
        }

        if (enabled->Contains(MetricKind::Volume) && IsMetricAvailable(MetricKind::Volume))
        {
            double volume = monitor::native::ReadMasterVolume();
            Monitor::Enter(_valueGate);
            try
            {
                _volume = Clamp01(volume);
            }
            finally
            {
                Monitor::Exit(_valueGate);
            }
        }

        SampleSnapshot^ snapshot = nullptr;
        Monitor::Enter(_valueGate);
        try
        {
            snapshot = gcnew SampleSnapshot(
                DateTimeOffset::Now,
                _cpuUsage,
                _memoryUsage,
                _diskUsage,
                _gpuUsages,
                _batteryPercent,
                _isCharging,
                _networkDown,
                _networkUp,
                TimeSpan::FromMilliseconds(static_cast<double>(Environment::TickCount64)));
            _last = snapshot;
        }
        finally
        {
            Monitor::Exit(_valueGate);
        }

        return snapshot;
    }

    void SamplingService::PublishSnapshot(SampleSnapshot^ snapshot)
    {
        Monitor::Enter(_publishGate);
        try
        {
            if (_frozen)
            {
                return;
            }

            SampleUpdated(this, gcnew SampleUpdatedEventArgs(snapshot));
        }
        finally
        {
            Monitor::Exit(_publishGate);
        }
    }

    void SamplingService::ResetDifferentialBaselines()
    {
        Monitor::Enter(_valueGate);
        try
        {
            _hasCpuPrevious = false;
            _hasNetworkPrevious = false;
        }
        finally
        {
            Monitor::Exit(_valueGate);
        }
    }

    void SamplingService::RefreshAvailabilityIfDue()
    {
        unsigned long long now = CurrentTick();
        bool due = false;
        Monitor::Enter(_valueGate);
        try
        {
            due = _volumeNextProbeTick == 0 || now >= _volumeNextProbeTick;
            if (due)
            {
                _volumeNextProbeTick = now + 30000;
            }
        }
        finally
        {
            Monitor::Exit(_valueGate);
        }

        if (!due)
        {
            return;
        }

        bool available = monitor::native::HasRenderEndpoint();
        bool changed = false;
        Monitor::Enter(_valueGate);
        try
        {
            changed = !_volumeKnown || _volumeAvailable != available;
            _volumeKnown = true;
            _volumeAvailable = available;
        }
        finally
        {
            Monitor::Exit(_valueGate);
        }

        if (changed)
        {
            // 无订阅者时编译器生成的 raise 访问器自带空判断，直接触发即可。
            AvailabilityChanged(this, EventArgs::Empty);
        }
    }
}

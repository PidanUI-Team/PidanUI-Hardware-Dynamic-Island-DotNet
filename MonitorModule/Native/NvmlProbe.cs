namespace MonitorModule.Native;

/// <summary>NVIDIA 温度与利用率读取；驱动缺失或非 N 卡时全部返回 null。</summary>
internal sealed class NvmlProbe : IDisposable
{
    private nint _device;
    private bool _initialized;

    public NvmlProbe()
    {
        try
        {
            if (NvmlApi.Init() == 0)
            {
                _initialized = true;
                if (NvmlApi.GetHandleByIndex(0, out _device) != 0)
                {
                    _device = 0;
                }
            }
        }
        catch
        {
            _initialized = false;
        }
    }

    public double? TryGetTemperature()
    {
        if (_device == 0)
        {
            return null;
        }

        try
        {
            return NvmlApi.GetTemperature(_device, 0, out uint temp) == 0 ? temp : null;
        }
        catch
        {
            return null;
        }
    }

    public double? TryGetUtilization()
    {
        if (_device == 0)
        {
            return null;
        }

        try
        {
            return NvmlApi.GetUtilizationRates(_device, out NvmlApi.Utilization util) == 0
                ? util.Gpu / 100.0
                : null;
        }
        catch
        {
            return null;
        }
    }

    public void Dispose()
    {
        if (!_initialized)
        {
            return;
        }

        try
        {
            // 卸载驱动的返回码不改变 Dispose 的结果；失败时驱动可能已自行卸载。
            _ = NvmlApi.Shutdown();
        }
        catch
        {
            // 驱动可能在进程退出阶段已卸载，忽略。
        }

        _initialized = false;
    }
}

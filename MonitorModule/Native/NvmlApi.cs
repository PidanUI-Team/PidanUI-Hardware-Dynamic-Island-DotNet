using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace MonitorModule.Native;

// ==== NVML（仅 NVIDIA） ====
// NVML 的 Windows APIENTRY 为 cdecl；x64 下与 stdcall 等价，仍显式声明避免歧义。
internal static partial class NvmlApi
{
    [LibraryImport("nvml.dll", EntryPoint = "nvmlInit_v2")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int Init();

    [LibraryImport("nvml.dll", EntryPoint = "nvmlShutdown")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int Shutdown();

    [LibraryImport("nvml.dll", EntryPoint = "nvmlDeviceGetHandleByIndex_v2")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int GetHandleByIndex(uint index, out nint device);

    [LibraryImport("nvml.dll", EntryPoint = "nvmlDeviceGetTemperature")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int GetTemperature(nint device, int sensor, out uint temperature);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Utilization
    {
        public uint Gpu;
        public uint Memory;
    }

    [LibraryImport("nvml.dll", EntryPoint = "nvmlDeviceGetUtilizationRates")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int GetUtilizationRates(nint device, out Utilization utilization);
}

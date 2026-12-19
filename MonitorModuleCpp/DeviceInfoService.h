#pragma once

#include "IDeviceInfoService.h"
#include "Native/NativeMetrics.h"

using namespace System;
using namespace System::Collections::Generic;

namespace MonitorModule
{
    /// <summary>
    /// 硬件名称查询：CPU 从注册表读取，GPU 首选 DXGI 适配器枚举（与占用率数组同序），
    /// 首次访问时读取并缓存。名称是静态信息，不随采样快照推送。
    /// </summary>
    public ref class DeviceInfoService sealed : IDeviceInfoService
    {
    public:
        DeviceInfoService()
        {
            _cpuName = nullptr;
            _gpuNames = nullptr;
        }

        virtual property String^ CpuName
        {
            String^ get()
            {
                if (_cpuName == nullptr)
                {
                    _cpuName = ReadCpuNameCore();
                }

                return _cpuName;
            }
        }

        virtual property IReadOnlyList<String^>^ GpuNames
        {
            IReadOnlyList<String^>^ get()
            {
                if (_gpuNames == nullptr)
                {
                    _gpuNames = ReadGpuNamesCore();
                }

                return _gpuNames;
            }
        }

    private:
        static String^ ReadCpuNameCore()
        {
            std::wstring name = monitor::native::ReadCpuName();
            return name.empty() ? "unknown" : gcnew String(name.c_str());
        }

        static IReadOnlyList<String^>^ ReadGpuNamesCore()
        {
            // 首选 DXGI 适配器目录：顺序与占用率数组（GpuUsages）同源同序，名称可直接对应。
            std::vector<std::wstring> names = monitor::native::GetHardwareAdapterNames();
            if (names.empty())
            {
                // DXGI 不可用时回退注册表枚举；顺序可能与占用率数组不一致，仅保底可读。
                names = monitor::native::ReadGpuNamesFromRegistry();
            }

            List<String^>^ result = gcnew List<String^>(static_cast<int>(names.size()));
            for (const std::wstring& name : names)
            {
                result->Add(gcnew String(name.c_str()));
            }

            return result;
        }

        String^ _cpuName;
        IReadOnlyList<String^>^ _gpuNames;
    };
}

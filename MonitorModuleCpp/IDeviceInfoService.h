#pragma once

using namespace System;
using namespace System::Collections::Generic;

namespace MonitorModule
{
    /// <summary>硬件名称查询契约：名称是静态信息，不随采样快照推送。</summary>
    public interface class IDeviceInfoService
    {
        property String^ CpuName { String^ get(); }

        /// <summary>GPU 名称列表，顺序与 GpuUsages 数组一致。</summary>
        property IReadOnlyList<String^>^ GpuNames { IReadOnlyList<String^>^ get(); }
    };
}

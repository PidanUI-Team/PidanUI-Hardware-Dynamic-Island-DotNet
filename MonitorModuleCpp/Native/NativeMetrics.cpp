// MonitorModuleCpp 原生实现：所有 Win32/COM/PDH 调用集中在此，托管层只做数据搬运。
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
// GetIfTable2 / MIB_IF_TABLE2 需要 Vista 以上的 SDK 目标版本；不显式声明会被 netioapi.h 整段跳过。
#define _WIN32_WINNT 0x0A00
#define NTDDI_VERSION 0x0A000000

#include <winsock2.h>
#include <ws2ipdef.h>
#include <windows.h>
#include <objbase.h>
#include <pdh.h>
#include <pdhmsg.h>
#include <dxgi1_2.h>
#include <iphlpapi.h>
#include <netioapi.h>
#include <mmdeviceapi.h>
#include <endpointvolume.h>

#include <algorithm>
#include <cwctype>
#include <map>
#include <string>
#include <utility>
#include <vector>

#include "NativeMetrics.h"

#pragma comment(lib, "pdh.lib")
#pragma comment(lib, "dxgi.lib")
#pragma comment(lib, "iphlpapi.lib")
#pragma comment(lib, "ole32.lib")
#pragma comment(lib, "advapi32.lib")

#pragma managed(push, off)

namespace monitor
{
namespace native
{
namespace
{
    // ==== 网速口径（与 C# 版 IsCountedInterface 对齐）====
    // 虚拟适配器会把宿主机流量再计一遍（Hyper-V vEthernet 最典型），已断开/隧道网卡只会引入噪声。
    const wchar_t* const kVirtualKeywords[] = {
        L"virtual", L"hyper-v", L"vmware", L"virtualbox", L"tap-", L"pseudo", L"loopback", L"wan miniport",
    };

    std::wstring ToLower(const wchar_t* text)
    {
        std::wstring lower(text != nullptr ? text : L"");
        std::transform(lower.begin(), lower.end(), lower.begin(), [](wchar_t c)
        {
            return static_cast<wchar_t>(std::towlower(c));
        });
        return lower;
    }

    bool LooksVirtual(const wchar_t* description, const wchar_t* alias)
    {
        std::wstring lowered = ToLower(description);
        lowered.append(L" ");
        lowered.append(ToLower(alias));
        for (const wchar_t* keyword : kVirtualKeywords)
        {
            if (lowered.find(keyword) != std::wstring::npos)
            {
                return true;
            }
        }

        return false;
    }

    // ==== DXGI 适配器目录 ====
    struct AdapterEntry
    {
        unsigned long long Luid = 0;
        std::wstring Name;
    };

    std::vector<AdapterEntry> g_adapters;
    bool g_adaptersLoaded = false;

    unsigned long long MakeLuid(const LUID& luid)
    {
        return (static_cast<unsigned long long>(static_cast<unsigned long>(luid.HighPart)) << 32)
            | static_cast<unsigned long>(luid.LowPart);
    }

    void ResetAdapters()
    {
        g_adapters.clear();
        g_adaptersLoaded = false;
    }

    void EnsureAdapters()
    {
        if (g_adaptersLoaded)
        {
            return;
        }

        g_adapters.clear();
        IDXGIFactory1* factory = nullptr;
        if (FAILED(CreateDXGIFactory1(__uuidof(IDXGIFactory1), reinterpret_cast<void**>(&factory))))
        {
            return;
        }

        for (UINT index = 0;; ++index)
        {
            IDXGIAdapter1* adapter = nullptr;
            if (factory->EnumAdapters1(index, &adapter) == DXGI_ERROR_NOT_FOUND)
            {
                break;
            }

            if (adapter == nullptr)
            {
                break;
            }

            DXGI_ADAPTER_DESC1 desc = {};
            if (SUCCEEDED(adapter->GetDesc1(&desc)) && (desc.Flags & DXGI_ADAPTER_FLAG_SOFTWARE) == 0)
            {
                AdapterEntry entry;
                entry.Luid = MakeLuid(desc.AdapterLuid);
                entry.Name = desc.Description;
                g_adapters.push_back(std::move(entry));
            }

            adapter->Release();
        }

        factory->Release();
        g_adaptersLoaded = true;
    }

    // gpu->adapter 索引；找不到返回 -1
    int IndexOfLuid(unsigned long long luid)
    {
        for (size_t i = 0; i < g_adapters.size(); ++i)
        {
            if (g_adapters[i].Luid == luid)
            {
                return static_cast<int>(i);
            }
        }

        return -1;
    }

    // ==== PDH：GPU 引擎利用率 ====
    PDH_HQUERY g_pdhQuery = nullptr;
    PDH_HCOUNTER g_pdhCounter = nullptr;
    DWORD g_pdhRetryAt = 0;
    std::vector<unsigned char> g_pdhBuffer;

    // 引擎类型分组键：同一张卡按引擎类型先求和，再跨类型取最大，
    // 避免把 3D + Copy + VideoDecode 简单相加导致超过 100%。
    // 实例名里的 engtype 片段是小写（engtype_3d / engtype_copy / engtype_security_1），
    // 因此直接取 engtype_ 之后的整段文本作为键，不做大小写敏感的白名单匹配。
    std::wstring ParseEngineType(const wchar_t* name)
    {
        const wchar_t* marker = wcsstr(name, L"engtype_");
        if (marker == nullptr)
        {
            return L"other";
        }

        return ToLower(marker + 8);
    }

    bool ParseLuid(const wchar_t* name, unsigned long long& luid)
    {
        // 实例名形如 pid_1234_luid_0x00000000_0x0000ABCD_phys_0_eng_0_engtype_3D
        const wchar_t* marker = wcsstr(name, L"luid_0x");
        if (marker == nullptr)
        {
            return false;
        }

        marker += 7; // 跳过 “luid_0x”

        // 实例名形如 luid_0x00000000_0x0000ABCD：先 8 位高 32 位，再 "_0x" + 8 位低 32 位。
        wchar_t highText[9] = {};
        wchar_t lowText[9] = {};
        wmemcpy(highText, marker, 8);
        marker += 8;
        if (wcsncmp(marker, L"_0x", 3) != 0)
        {
            return false;
        }

        wmemcpy(lowText, marker + 3, 8);
        unsigned long high = wcstoul(highText, nullptr, 16);
        unsigned long low = wcstoul(lowText, nullptr, 16);
        luid = (static_cast<unsigned long long>(high) << 32) | low;
        return true;
    }

    void ResetPdh()
    {
        if (g_pdhCounter != nullptr)
        {
            PdhRemoveCounter(g_pdhCounter);
            g_pdhCounter = nullptr;
        }

        if (g_pdhQuery != nullptr)
        {
            PdhCloseQuery(g_pdhQuery);
            g_pdhQuery = nullptr;
        }

        g_pdhRetryAt = 0;
    }
}
}
}

namespace monitor
{
namespace native
{
    bool ReadCpuTimes(CpuTimes& times)
    {
        FILETIME idle = {};
        FILETIME kernel = {};
        FILETIME user = {};
        if (GetSystemTimes(&idle, &kernel, &user) == 0)
        {
            return false;
        }

        auto toUll = [](const FILETIME& value)
        {
            ULARGE_INTEGER merged;
            merged.LowPart = value.dwLowDateTime;
            merged.HighPart = value.dwHighDateTime;
            return static_cast<unsigned long long>(merged.QuadPart);
        };

        // 内核时间已含空闲时间，因此总时间 = 内核 + 用户
        times.Idle = toUll(idle);
        times.Total = toUll(kernel) + toUll(user);
        return true;
    }

    double ReadMemoryUsage()
    {
        MEMORYSTATUSEX status = {};
        status.dwLength = sizeof(status);
        if (GlobalMemoryStatusEx(&status) == 0 || status.ullTotalPhys == 0)
        {
            return 0.0;
        }

        // 用“已用/总物理内存”，不用 dwMemoryLoad（后者按含页面文件的可用量估算，粒度粗）
        unsigned long long used = status.ullTotalPhys - status.ullAvailPhys;
        return static_cast<double>(used) / static_cast<double>(status.ullTotalPhys);
    }

    double ReadDiskUsage()
    {
        // 口径与 C# 版一致：固定磁盘的空间占用率，而不是 PDH 繁忙度。
        unsigned long long totalBytes = 0;
        unsigned long long freeBytes = 0;
        DWORD mask = GetLogicalDrives();
        for (int letter = 0; letter < 26; ++letter)
        {
            if ((mask & (1u << letter)) == 0)
            {
                continue;
            }

            wchar_t root[4] = { static_cast<wchar_t>(L'A' + letter), L':', L'\\', L'\0' };
            if (GetDriveTypeW(root) != DRIVE_FIXED)
            {
                continue;
            }

            ULARGE_INTEGER availableToCaller = {};
            ULARGE_INTEGER total = {};
            ULARGE_INTEGER free = {};
            if (GetDiskFreeSpaceExW(root, &availableToCaller, &total, &free) == 0 || total.QuadPart == 0)
            {
                continue;
            }

            totalBytes += total.QuadPart;
            freeBytes += free.QuadPart;
        }

        if (totalBytes == 0)
        {
            return 0.0;
        }

        return static_cast<double>(totalBytes - freeBytes) / static_cast<double>(totalBytes);
    }

    BatteryReading ReadBattery()
    {
        BatteryReading reading;
        SYSTEM_POWER_STATUS status = {};
        if (GetSystemPowerStatus(&status) == 0)
        {
            return reading;
        }

        // BatteryFlag == 128（无系统电池）或百分比 255（未知）都表示没有可用电池数据。
        if (status.BatteryFlag == 128 || status.BatteryLifePercent == 255)
        {
            return reading;
        }

        reading.HasValue = true;
        // 与 C# 版一致：百分比保持 0~100 原始刻度（界面自行除以 100），充电只看是否接了交流电。
        reading.Percent = static_cast<float>(status.BatteryLifePercent);
        reading.Charging = status.ACLineStatus == 1;
        return reading;
    }

    bool ReadNetworkTotals(unsigned long long& received, unsigned long long& sent)
    {
        received = 0;
        sent = 0;

        MIB_IF_TABLE2* table = nullptr;
        if (GetIfTable2(&table) != NO_ERROR || table == nullptr)
        {
            return false;
        }

        for (ULONG i = 0; i < table->NumEntries; ++i)
        {
            const MIB_IF_ROW2& row = table->Table[i];
            if (row.OperStatus != IfOperStatusUp)
            {
                continue;
            }

            if (row.Type == IF_TYPE_SOFTWARE_LOOPBACK || row.Type == IF_TYPE_TUNNEL)
            {
                continue;
            }

            if (LooksVirtual(row.Description, row.Alias))
            {
                continue;
            }

            received += row.InOctets;
            sent += row.OutOctets;
        }

        FreeMibTable(table);
        return true;
    }

    bool HasRenderEndpoint()
    {
        bool initialized = false;
        HRESULT hr = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
        if (SUCCEEDED(hr))
        {
            initialized = true;
        }
        else if (hr != RPC_E_CHANGED_MODE)
        {
            return false;
        }

        IMMDeviceEnumerator* enumerator = nullptr;
        IMMDevice* device = nullptr;
        bool hasEndpoint = false;
        if (SUCCEEDED(CoCreateInstance(__uuidof(MMDeviceEnumerator), nullptr, CLSCTX_ALL,
            __uuidof(IMMDeviceEnumerator), reinterpret_cast<void**>(&enumerator)))
            && enumerator != nullptr)
        {
            if (SUCCEEDED(enumerator->GetDefaultAudioEndpoint(eRender, eConsole, &device)) && device != nullptr)
            {
                hasEndpoint = true;
            }
        }

        if (device != nullptr)
        {
            device->Release();
        }

        if (enumerator != nullptr)
        {
            enumerator->Release();
        }

        if (initialized)
        {
            CoUninitialize();
        }

        return hasEndpoint;
    }

    double ReadMasterVolume()
    {
        HRESULT hr = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
        if (FAILED(hr) && hr != RPC_E_CHANGED_MODE)
        {
            return 0.0;
        }

        double volume = 0.0;
        IMMDeviceEnumerator* enumerator = nullptr;
        IMMDevice* device = nullptr;
        IAudioEndpointVolume* endpoint = nullptr;
        if (SUCCEEDED(CoCreateInstance(__uuidof(MMDeviceEnumerator), nullptr, CLSCTX_ALL,
            __uuidof(IMMDeviceEnumerator), reinterpret_cast<void**>(&enumerator)))
            && enumerator != nullptr
            && SUCCEEDED(enumerator->GetDefaultAudioEndpoint(eRender, eConsole, &device))
            && device != nullptr
            && SUCCEEDED(device->Activate(__uuidof(IAudioEndpointVolume), CLSCTX_ALL, nullptr,
                reinterpret_cast<void**>(&endpoint)))
            && endpoint != nullptr)
        {
            float level = 0.0f;
            if (SUCCEEDED(endpoint->GetMasterVolumeLevelScalar(&level)))
            {
                volume = static_cast<double>(level);
            }
        }

        if (endpoint != nullptr)
        {
            endpoint->Release();
        }

        if (device != nullptr)
        {
            device->Release();
        }

        if (enumerator != nullptr)
        {
            enumerator->Release();
        }

        return volume;
    }

    void ResetAudioEndpoint()
    {
        // 本实现每拍重新解析端点（不缓存 IMMDevice），因此清理动作只用于对齐 C# 版的 API 形状。
    }

    GpuReading ReadGpuUtilizations()
    {
        GpuReading reading;
        EnsureAdapters();
        if (g_adapters.empty())
        {
            return reading;
        }

        DWORD now = GetTickCount();
        if (g_pdhQuery == nullptr)
        {
            if (g_pdhRetryAt != 0 && now < g_pdhRetryAt)
            {
                return reading;
            }

            if (PdhOpenQueryW(nullptr, 0, &g_pdhQuery) != ERROR_SUCCESS)
            {
                g_pdhQuery = nullptr;
                g_pdhRetryAt = now + 5000;
                return reading;
            }

            if (PdhAddEnglishCounterW(g_pdhQuery, L"\\GPU Engine(*)\\Utilization Percentage", 0, &g_pdhCounter) != ERROR_SUCCESS)
            {
                ResetPdh();
                g_pdhRetryAt = now + 5000;
                return reading;
            }

            PdhCollectQueryData(g_pdhQuery);
            // 第一拍只有基准值，肯定是 0，直接按不可用返回。
            g_pdhRetryAt = 0;
            return reading;
        }

        if (PdhCollectQueryData(g_pdhQuery) != ERROR_SUCCESS)
        {
            ResetPdh();
            g_pdhRetryAt = now + 5000;
            return reading;
        }

        DWORD bufferSize = 0;
        DWORD itemCount = 0;
        PDH_STATUS status = PdhGetFormattedCounterArrayW(g_pdhCounter, PDH_FMT_DOUBLE, &bufferSize, &itemCount, nullptr);
        if (status != PDH_MORE_DATA && status != ERROR_SUCCESS)
        {
            ResetPdh();
            g_pdhRetryAt = now + 5000;
            return reading;
        }

        if (bufferSize == 0 || itemCount == 0)
        {
            // 无实例（全空闲/计数器未就绪）：给空值数组，让界面显示 “—”。
            reading.Available = true;
            reading.Values.assign(g_adapters.size(), 0.0);
            reading.HasValue.assign(g_adapters.size(), 0);
            return reading;
        }

        // 多留 4KB 余量：实例数会在两次查询之间变化，PDH 会返回 PDH_MORE_DATA。
        g_pdhBuffer.assign(bufferSize + 4096, 0);
        auto* items = reinterpret_cast<PDH_FMT_COUNTERVALUE_ITEM_W*>(g_pdhBuffer.data());
        status = PdhGetFormattedCounterArrayW(g_pdhCounter, PDH_FMT_DOUBLE, &bufferSize, &itemCount, items);
        if (status == PDH_MORE_DATA)
        {
            g_pdhBuffer.resize(bufferSize + 4096, 0);
            items = reinterpret_cast<PDH_FMT_COUNTERVALUE_ITEM_W*>(g_pdhBuffer.data());
            status = PdhGetFormattedCounterArrayW(g_pdhCounter, PDH_FMT_DOUBLE, &bufferSize, &itemCount, items);
        }

        if (status != ERROR_SUCCESS)
        {
            ResetPdh();
            g_pdhRetryAt = now + 5000;
            return reading;
        }

        // (luid, 引擎类型) -> 该引擎类型的总利用率
        std::map<std::pair<unsigned long long, std::wstring>, double> engineSums;
        for (DWORD i = 0; i < itemCount; ++i)
        {
            if (items[i].FmtValue.CStatus != PDH_CSTATUS_VALID_DATA
                && items[i].FmtValue.CStatus != PDH_CSTATUS_NEW_DATA)
            {
                continue;
            }

            unsigned long long luid = 0;
            if (!ParseLuid(items[i].szName, luid))
            {
                continue;
            }

            std::wstring engineType = ParseEngineType(items[i].szName);
            double value = items[i].FmtValue.doubleValue;
            if (value < 0.0)
            {
                value = 0.0;
            }

            engineSums[std::make_pair(luid, engineType)] += value;
        }

        reading.Available = true;
        reading.Values.assign(g_adapters.size(), 0.0);
        reading.HasValue.assign(g_adapters.size(), 0);

        std::vector<unsigned char> seen(g_adapters.size(), 0);
        for (const auto& entry : engineSums)
        {
            int index = IndexOfLuid(entry.first.first);
            if (index < 0)
            {
                continue;
            }

            double percent = entry.second / 100.0;
            if (!seen[static_cast<size_t>(index)] || percent > reading.Values[static_cast<size_t>(index)])
            {
                reading.Values[static_cast<size_t>(index)] = percent;
                seen[static_cast<size_t>(index)] = 1;
            }
        }

        reading.HasValue.assign(seen.begin(), seen.end());
        return reading;
    }

    std::vector<std::wstring> GetHardwareAdapterNames()
    {
        EnsureAdapters();
        std::vector<std::wstring> names;
        names.reserve(g_adapters.size());
        for (const AdapterEntry& entry : g_adapters)
        {
            names.push_back(entry.Name);
        }

        return names;
    }

    std::vector<std::wstring> ReadGpuNamesFromRegistry()
    {
        std::vector<std::wstring> names;
        HKEY root = nullptr;
        if (RegOpenKeyExW(HKEY_LOCAL_MACHINE,
            L"SYSTEM\\CurrentControlSet\\Control\\Class\\{4d36e968-e325-11ce-bfc1-08002be10318}",
            0, KEY_READ, &root) != ERROR_SUCCESS)
        {
            return names;
        }

        for (DWORD index = 0;; ++index)
        {
            wchar_t subKeyName[256] = {};
            DWORD nameLength = static_cast<DWORD>(sizeof(subKeyName) / sizeof(wchar_t));
            if (RegEnumKeyExW(root, index, subKeyName, &nameLength, nullptr, nullptr, nullptr, nullptr) != ERROR_SUCCESS)
            {
                break;
            }

            // 设备实例键是纯数字（0000、0001…）；Properties / Configuration 等管理键跳过。
            bool numeric = nameLength > 0;
            for (DWORD i = 0; i < nameLength; ++i)
            {
                if (subKeyName[i] < L'0' || subKeyName[i] > L'9')
                {
                    numeric = false;
                    break;
                }
            }

            if (!numeric)
            {
                continue;
            }

            // 逐键容错：单个键权限不足或被并发删除只跳过该键。
            HKEY device = nullptr;
            if (RegOpenKeyExW(root, subKeyName, 0, KEY_READ, &device) != ERROR_SUCCESS)
            {
                continue;
            }

            wchar_t desc[512] = {};
            DWORD size = static_cast<DWORD>(sizeof(desc) - sizeof(wchar_t));
            DWORD type = 0;
            if (RegQueryValueExW(device, L"DriverDesc", nullptr, &type,
                reinterpret_cast<LPBYTE>(desc), &size) == ERROR_SUCCESS
                && type == REG_SZ && desc[0] != L'\0')
            {
                names.emplace_back(desc);
            }

            RegCloseKey(device);
        }

        RegCloseKey(root);
        return names;
    }

    std::wstring ReadCpuName()
    {
        HKEY key = nullptr;
        if (RegOpenKeyExW(HKEY_LOCAL_MACHINE, L"HARDWARE\\DESCRIPTION\\System\\CentralProcessor\\0", 0,
            KEY_READ, &key) != ERROR_SUCCESS)
        {
            return std::wstring();
        }

        wchar_t buffer[256] = {};
        DWORD size = static_cast<DWORD>(sizeof(buffer) - sizeof(wchar_t));
        DWORD type = 0;
        std::wstring name;
        if (RegQueryValueExW(key, L"ProcessorNameString", nullptr, &type,
            reinterpret_cast<LPBYTE>(buffer), &size) == ERROR_SUCCESS && type == REG_SZ)
        {
            name.assign(buffer);
            while (!name.empty() && name.back() == L' ')
            {
                name.pop_back();
            }
        }

        RegCloseKey(key);
        return name;
    }

    void ResetNativeCaches()
    {
        ResetPdh();
        ResetAdapters();

        // CoreAudio 无缓存句柄，无需额外释放；保留函数以便统一清理入口。
        ResetAudioEndpoint();
    }
}
}

#pragma managed(pop)

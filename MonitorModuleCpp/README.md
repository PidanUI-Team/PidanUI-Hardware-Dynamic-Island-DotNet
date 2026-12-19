# MonitorModuleCpp（C++/CLI 试验版采样模块）

本目录是 **试验分支 `experiment/cpp-cli-monitor`** 的产物：把原来的 C# 采样类库 `MonitorModule`
改写为 **C++/CLI（/clr:netcore）** 类库，验证「托管接口 + 原生实现」这条路在 .NET 10 上是否可行。

对外命名空间、类型名、成员签名与 C# 版一一对应（`MonitorModule.SamplingService`、
`MonitorModule.Models.SampleSnapshot`、`MonitorModule.GpuCatalog` …），目的是将来可以**直接替换
`DynamicIsland` 的 `ProjectReference` 而不改界面代码**。

> 结论先行：程序集能构建、能被 .NET 10 进程加载、能跑出与 C# 版同量级的读数与性能。
> 但**部署时必须把 `ijwhost.dll` 放到应用目录**，且 **`dotnet build` 无法构建本工程**，详见下文。

## 1. 为什么会有这个试验

C# 版为了绕开封送与 COM 互操作的开销，前几轮已经把音频端点、PDH、DXGI 全部改成裸指针实现
（`ComImport` 被丢弃，改走 `CoCreateInstance` + vtable 槽位）。既然如此，用 C++/CLI 直接写原生代码
可以省掉「C# 里写 unsafe + 手写 vtable」这层别扭，同时保留托管类型给界面用。

## 2. 工程结构

| 文件 | 作用 |
| --- | --- |
| `MonitorModuleCpp.vcxproj` | C++/CLI 工程（`CLRSupport=NetCore`、`v145` 工具集、x64、net10.0-windows10.0.19041.0） |
| `Models/MetricKind.h` | 指标枚举，数值顺序与 C# 版一致 |
| `Models/SampleSnapshot.h` | 快照与两个事件参数类型（含 `MaxGpuUsage` 的 null 语义） |
| `ISamplingService.h` | 采样契约，逐成员对齐 C# 接口 |
| `SamplingService.h` / `.cpp` | 采样服务：后台线程、冻结/恢复、差分基准、可用性三态、发布闸门 |
| `DeviceInfoService.h` / `IDeviceInfoService.h` | CPU/GPU 名称（DXGI 优先，注册表回退） |
| `GpuCatalog.h` | 同名 GPU 分组去重，保留「曾给出有效读数」的卡 |
| `Native/NativeMetrics.h` | 纯原生接口声明（不引入任何 Windows 头，供托管编译单元 include） |
| `Native/NativeMetrics.cpp` | 全部 Win32/COM/PDH 实现，整段 `#pragma managed(push, off)` |

托管代码只做数据搬运与状态机，**不直接接触 Windows SDK**；原生代码不持有任何托管句柄。
`GpuReading` 等结构用 `std::vector` 把数据带回托管侧再转成 `List<T>`，避免在 `/clr` 下混用数组与泛型接口。

## 3. 口径与 C# 版保持一致（重点）

| 指标 | 实现 | 注意点 |
| --- | --- | --- |
| CPU | `GetSystemTimes` 差分 | 内核时间已含空闲时间，总时间 = 内核 + 用户 |
| 内存 | `GlobalMemoryStatusEx` | 用「已用/总物理内存」，不用 `dwMemoryLoad` |
| 磁盘 | 固定磁盘空间占用率 | **不是 PDH 繁忙度**：遍历 `DRIVE_FIXED`，`1 - free/total` |
| GPU | PDH `\GPU Engine(*)\Utilization Percentage` + DXGI 目录 | 按 (LUID, 引擎类型) 先求和再跨类型取最大；无实例的适配器给 `null` 而不是 0 |
| 电池 | `GetSystemPowerStatus` | 百分比保持 **0~100** 原始刻度（界面自己除 100）；充电只看 `ACLineStatus == 1` |
| 网速 | `GetIfTable2` 差分 / 实际耗时 | 过滤回环、隧道与虚拟网卡（与 C# 的 `IsCountedInterface` 同关键词表）；负差分按 0 |
| 音量 | CoreAudio（`IMMDeviceEnumerator` + `IAudioEndpointVolume`） | 用真实 COM 接口，不再手写 vtable 槽位 |
| 亮度 / 蓝牙 / Wi-Fi | **未移植** | `IsMetricAvailable` 直接返回 `false`，界面会隐藏这三列 |

冻结语义与 C# 版逐条对齐：

- `Freeze()` 记录「冻结前是否在跑」，停线程并在锁外等它退出，再与发布闸门同步，返回后一定不会再派发 `SampleUpdated`；
- 冻结期间 `CollectOnce()` 直接返回缓存快照，不会采出「冻结之后」的新数值；
- `Resume()` 只重新拉起「冻结前在跑」的实例，并清空 CPU/网速差分基准，避免第一拍出现跨越冻结时长的尖峰；
- `Start()` 在冻结状态下不生效，恢复只能走 `Resume()`。

## 4. 构建

**必须用 Visual Studio 的 MSBuild，`dotnet build` 不能构建 `vcxproj`：**

```powershell
& 'C:\Program Files\Microsoft Visual Studio\18\Insiders\MSBuild\Current\Bin\amd64\MSBuild.exe' `
  MonitorModuleCpp\MonitorModuleCpp.vcxproj /p:Configuration=Release /p:Platform=x64 /v:m
```

产物：`MonitorModuleCpp\x64\Release\MonitorModuleCpp.dll`（托管程序集 + 原生代码，`ProcessorArchitecture=Amd64`）。

工具链要求（本机已验证）：VS 18 Insiders + MSVC 14.52（工具集 `v145`）+ Windows SDK 10.0.26100.0 +
.NET 10 引用程序集；`lib\x64` 下需有 `msvcmrt_netcore.lib`。

## 5. 部署要求（踩过的坑）

1. **`ijwhost.dll` 必须随应用一起部署。** C++/CLI（IJW）程序集加载时需要它，
   缺失时表现为 `FileNotFoundException: 找不到指定的模块`（`ERROR_MOD_NOT_FOUND`），
   而且是在 JIT 解析类型时就抛，`Main` 第一行都可能执行不到。
   它位于 `C:\Program Files\dotnet\packs\Microsoft.NETCore.App.Host.win-x64\<ver>\runtimes\win-x64\native\ijwhost.dll`，
   发布/打包时复制到应用目录即可。
2. **只能 x64。** 与主程序一致，不做 32 位。
3. C++/CLI 程序集在 .NET 10 下由默认 `AssemblyLoadContext` 加载；若从「非资源清单」位置加载，
   需自行确保 `ijwhost.dll` 与应用可访问。

## 6. 实测数据（本机：Ryzen 7 3750H + GTX 1650 + Vega 10，Win11）

| 项目 | C++/CLI 版 | C# 版（对照） |
| --- | --- | --- |
| `CollectOnce()` | **7.5 ms/次** | 9.3 ms/次 |
| 首次采样到位 | ≈2.5 s（首拍含 DXGI/PDH/CoreAudio 初始化） | ≈3.8 s（含构造期网卡枚举） |
| GPU 读数 | `[0.0973, 0.0000, null]` | `[0.0000, 0.0000, null]` |
| 冻结 | 快照引用不变、无多余事件 ✓ | 同 |
| 可用性 | Volume=True，Brightness/Bluetooth/Wifi=False | 同（探测受硬件决定） |

第三块卡（重复出现的 Vega 10）恒为 `null`，与 C# 版的「降级卡」判定一致，`ActiveGpuIndices` 只累积
`[0,1]`。

## 7. 已知限制

- **亮度（WMI）与蓝牙/Wi-Fi（WinRT）未移植**。`/clr` 与 C++/WinRT 混用有已知坑，且这三项在
  v1.2 只是「开关状态/亮度百分比」，优先级最低；当前实现让界面按「硬件不可用」隐藏这三列。
- 仅实现了 `SamplingService`、`DeviceInfoService`、`GpuCatalog` 与模型类型；原 C# 版里的
  一些内部辅助类（如 `MetricAvailability` 枚举）用等价字段代替，不对外暴露。
- 首次采样前的 2~3 秒内，界面会看到构造期那一拍（只有电池有效）的数据，与 C# 版行为一致。
- 本目录**不在** `PidanUI-Hardware-Dynamic-Island-DotNet.slnx` 中：`dotnet build` 无法构建 vcxproj，
  加进解决方案会让 CI 的 `dotnet build` 直接失败。是否切换主工程引用，需要单独评估构建体系。

## 8. 如何验证

1. 用上面第 4 节的命令构建 `Release|x64`；
2. 新建任意 `net10.0-windows10.0.19041.0`、`PlatformTarget=x64` 的控制台工程，
   以 `HintPath` 引用 `MonitorModuleCpp.dll`，并把 `ijwhost.dll` 复制到输出目录；
3. 按 `ISamplingService` 调用：`Start()` → 等 3 秒 → `GetSnapshot()` / `GetGpuUsages()` /
   `Freeze()` → `Resume()` → `Dispose()`，读数应与 C# 版同量级。

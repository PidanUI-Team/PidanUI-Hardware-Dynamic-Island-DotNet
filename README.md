# PidanUI 硬件监控灵动岛（WPF 版）

由 Python/tkinter 版 `PIDAN-UI-LINDONG-EGGY` 重写而来：.NET 10 + C# 14，双项目解决方案。当前正式版为 v1.1.5（程序集版本 `1.1.5.1`，面向用户展示版本见 `AppConstants.cs`；采样模块 `MonitorModule` 为 `1.1.0.2`）。

## 项目结构

- `MonitorModule`：纯采样类库（PDH / Win32），零 NuGet 依赖、零界面依赖；GPU 监控只读取 PDH `GPU Engine` 利用率，不依赖 NVIDIA 驱动，也不读取温度。调用方式详见 [MonitorModule/README.md](https://github.com/PidanUI-Team/Hardware-Monitor-Module/blob/master/README.md)。
  - `ISamplingService` 同时提供 `SampleUpdated` 事件、`GetSnapshot()` 与 `CollectOnce()`，三者复用唯一 `CollectCore()`；另有 `IsFrozen` / `Freeze()` / `Resume()` 冻结语义，冻结时只停后台循环、保留缓存读数。
  - 系统 API 导入均使用 `[LibraryImport]`。
- `DynamicIsland`：WPF 应用，包含配置、自启、主题、轮换、托盘、运行日志、错误报告服务与全部界面。
  - `Native/WindowApi.cs` 负责与窗口操作相关的系统 API 导入，统一使用 `[LibraryImport]`。
  - 主胶囊为无边框逐像素透明窗，默认不置顶（可在设置或右键菜单开启「置顶灵动岛」）；设置面板为模态三页 Dialog；报告窗为非模态可缩放 Dialog。

## 构建与运行

目标机需安装 **.NET 10 Desktop Runtime**（框架依赖发布）。

```bash
dotnet build PidanUI-Hardware-Dynamic-Island-DotNet.slnx -c Release
dotnet build MonitorModule/MonitorModule.csproj -c Release
dotnet run --project DynamicIsland/DynamicIsland.csproj -c Release
dotnet publish DynamicIsland/DynamicIsland.csproj -c Release -r win-x64 --self-contained false -o publish
```

`publish` 只针对启动项目，`MonitorModule.dll` 会随 `ProjectReference` 自动进入产物。

## 功能与交互

- 顶部居中胶囊常驻显示 CPU / 内存 / GPU / 磁盘 / 网速（网速同时显示下行与上行，格式 `↓下行 ↑上行`）；台式机自动隐藏电池列。每个监控项都可在设置里单独开关，关闭后既不采集也不占列，胶囊宽度随可见列数自动变化。
- 设置面板为 440×430 的三页 Dialog：**常规与外观**（主题、置顶灵动岛、开机自启动、出错时静默重启、图片背景与上传）、**硬件监控**（刷新频率、GPU 占用显示、监控项开关）、**关于**（版本、访问仓库、收起托盘、退出）；切换主题时整个面板跟随换肤。
- GPU 占用显示可切换：右键「GPU 显示」子菜单或设置页下拉，可选「全部（取最大）」或指定某块显卡，选择写入 `config.json` 并在重启后保留。菜单只列出可正常采样的卡：名称唯一的卡始终保留，同名降级卡按采样结果去重，整组无数据时先全部保留；选中的卡不可用会自动回退为「全部取最大」，只有一块可用卡时不显示该菜单。
- 四套主题（深色 / 粉白 / 冷白 / 薄荷），图片背景模式下临时锁定经典黑并禁用主题切换，退出后还原用户主题；背景图上方叠加暗色蒙层，保证监控读数在亮色图片上仍清晰；轮换间隔可在设置里手动输入 5~3600 秒。
- 单实例运行：用命名 Mutex 抢占；重复启动时第二个进程直接找到已存在进程的主窗口并调用 `SetForegroundWindow` 置前后退出（置顶窗口同样会激活置前）；收进托盘时本窗仍保留原生句柄，第二实例激活它会触发主实例恢复显示。
- 主胶囊可用鼠标左键拖动到任意位置。齿轮打开设置；右键菜单覆盖刷新频率、主题、GPU 显示、重置灵动岛位置、更多设置、图片背景、问题反馈、收起托盘与退出。
- 「置顶灵动岛」默认关闭；关闭状态下全屏应用（游戏 / 视频）会自然盖住胶囊，无需单独的全屏自动隐藏开关。旧版本残留的 `fullscreen_hide` 配置项会在启动时自动删除。
- 「收起为托盘图标」使用系统托盘，不再有原版可拖拽的 mini 悬浮窗；托盘信息（ToolTip）固定显示“PidanUI 硬件监控灵动岛”，托盘菜单提供显示灵动岛、设置与退出；图片背景关闭时胶囊右键菜单里的“选择轮换图”与“下一张图片”会置灰。收起时监控模块会自动冻结（停止后台采集、读数定格），从托盘恢复时再解冻；恢复会清空 CPU / 网速差分基准，不会把停留时长算成尖峰。
- 旧 VBS 开机自启会迁移为启动文件夹 `.lnk`，避免双启。
- 右键菜单「问题反馈 / 生成报告」打开非模态错误报告窗口：汇总版本、系统、CPU/GPU、.NET、程序目录与最近异常，可一键复制。反馈方式三者并存——反馈网站、创建 GitHub Issue、反馈邮箱；邮件通过 `mailto` 自动带上报告正文，收件人与抄送为邮箱列表（集中在 `AppConstants` 维护）。
- DEBUG 构建额外提供「调试功能」折叠菜单（Release 产物中不存在，源码由 `#if DEBUG` 排除）：「手动抛出测试异常」用于验证报告生成与堆栈信息；「触发不可恢复异常」抛出一个托管的 `OutOfMemoryException`（不会真的申请内存），并在执行前二次确认，用于验证致命异常处理流程；「冻结采样 / 恢复采样」用于手动验证读数定格与解冻效果（平时只在收起托盘或致命异常时被动触发）。
- 遇到不可恢复的异常（内存耗尽、栈溢出、访问违例等）时不会直接闪退：监控模块先冻结并析构，界面读数定格在最后一帧，窗口从托盘恢复显示，然后询问是否重启——选「是」重启程序，关闭提示或选「否」则退出，避免程序带着未知状态继续运行。开启「出错时静默重启」后跳过询问直接重启；重启前会先释放单实例互斥体，保证新进程能正常接替。

## 实现要点

- **读数格式化零堆分配**：每秒刷新原本要走多次字符串插值，现改为 `Span<char>` 入口（`Formatting` 的 `Percent` / `Speed` / `Battery` / `Network`），每次刷新只 `stackalloc` 一块 `char[32]`，各列共用；内容未变时不重建字符串、不发通知，圆环变化小于 0.002 时同样跳过。
- **冻结语义**：`Freeze()` 只取消后台 `PeriodicTimer`，不释放 PDH 句柄、不改写缓存，因此恢复成本很低；`Resume()` 仅对“冻结前确实在运行”的实例生效，`Start()` 在冻结期间直接返回，冻结只能由 `Resume()` 解除。
- **PDH 解析去分配**：`MonitorModule` 的实例名解析改用 `Span`，聚合表与缓冲复用，采样不再为每一拍分配临时集合；`Stop()` / `Dispose()` 不在调用线程等待采样循环结束。

## 数据与目录

- 配置：程序目录下的 `config.json`（与可执行文件同目录），持久化 `theme` / `photos` / `photo_interval` / `refresh_interval` / `topmost`（默认 `false`）/ `silent_restart`（默认 `false`）/ `gpu_index`（默认 `-1`，即全部取最大），监控项开关记在 `metrics` 下（`cpu` / `mem` / `gpu` / `disk` / `bat` / `net`，未配置的项默认启用），其他键原样保留；不写注册表。开机自启状态由启动文件夹 `.lnk` 持久化（同样是文件）。
- 启动时会探测程序目录写权限；不可写且当前不是管理员时，会自动以管理员身份重启一次（用户取消 UAC 则继续以原权限运行）。
- 日志：程序目录 `Logs/app-yyyy-MM-dd.log`，按日分文件记录启动、配置变更、托盘与异常事件，自动保留最近 14 天，过期自动删除；日志目录同时显示在错误报告窗口里。
- 图片背景：程序目录旁外部 `carousel/*.png`，按灵动岛面板实际宽高比（满列 694×40，约 17.4:1）居中裁剪并等比输出 1200px 宽 PNG，贴图时既不变形也不被二次裁切；不随程序打包。
- 反馈渠道：反馈网站 https://eggyui.mysxl.cn ；创建 GitHub Issue https://github.com/PidanUI-Team/PidanUI-Hardware-Dynamic-Island-DotNet/issues/new ；反馈邮件（收件人和抄送邮箱列表见 `AppConstants.cs`）。

## 许可证结构

本项目采用**双许可证结构**，按模块划分：

| 模块 | 许可证 | 说明 |
| --- | --- | --- |
| `DynamicIsland`（界面模块） | **GPL v3** | 许可证全文见仓库根目录的 `LICENSE-DynamicIsland` |
| `MonitorModule`（监控模块） | **MIT** | 许可证全文见 `MonitorModule/LICENSE` |

- 仅 `DynamicIsland` 界面模块部分是《蛋仔派对》的二次创作，受 GPL v3 约束，禁止商业用途；`MonitorModule` 监控模块为独立的通用硬件采样类库，与《蛋仔派对》无关，按 MIT 单独授权。
- 两个模块通过 `ProjectReference` 独立编译链接，不构成整体衍生，各自保留原有授权。在 `MonitorModule` 之外复用其代码时，遵循 MIT 即可；复用或修改 `DynamicIsland` 的代码，则需整体遵循 GPL v3。

## 子模块注意事项

`MonitorModule` 以 **Git 子模块**（submodule）形式引入，指向独立仓库 `PidanUI-Team/Hardware-Monitor-Module`，有自己独立的提交历史、版本与许可证：

- **克隆本仓库时**请使用 `git clone --recurse-submodules`；对已克隆的仓库补拉子模块用 `git submodule update --init --recursive`，否则 `MonitorModule` 目录为空，解决方案无法编译。
- **不要在本仓库内直接修改 `MonitorModule` 的内容**：对其的改动应提交到子模块自身的仓库，再在本仓库中更新子模块指针（`git add MonitorModule` 后提交）。直接改动会导致子模块处于脏（dirty）状态且无法作为指针推送。
- 子模块指向的提交以指针为准；拉取上游更新后记得同步：`git submodule update --remote MonitorModule`。
- 子模块内代码仅遵循其 MIT 许可证，本仓库的 GPL v3 不覆盖、也不改变其授权范围。

## 已知限制

多显示器仅按主屏计算；开启置顶时独占全屏游戏仍可能压过胶囊，关闭置顶则全屏应用会正常遮挡；GPU 利用率按物理适配器逐卡采样（DXGI 枚举顺序），多显卡可切换显示，PDH `GPU Engine` 计数器缺失时 GPU 利用率静默降级为“—”，不会读取温度或调用厂商驱动；网速排除回环、虚拟、隧道与未连接网卡，只统计 IPv4，因此 VPN / WSL / 容器网卡不会污染读数。

窗口必须开启 `AllowsTransparency`（配合 `WindowStyle=None` 的逐像素透明窗）：关闭后圆角边缘会露出黑色底，无法实现圆角与投影。该设置会让窗口走软件渲染，相较硬件加速有一定性能开销，但本应用只有单窗口、刷新频率 ≥1 秒，这部分开销可以接受，属于有意取舍。

## 版权与免责声明

- 仅界面模块（`DynamicIsland`，GPL v3 部分）为本项目对《蛋仔派对》的粉丝二次创作，非官方出品，禁止商业用途；监控模块（`MonitorModule`，MIT 部分）不涉及《蛋仔派对》相关内容。
- 所有视觉元素均为重新绘制或从合法渠道获取，未使用游戏拆包/解包资源。
- 《蛋仔派对》是网易游戏的注册商标，Windows 是微软公司的注册商标。
- 本项目与网易、微软无任何隶属或赞助关系。

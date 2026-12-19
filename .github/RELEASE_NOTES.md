# v1.1.10（正式版）

v1.1.10 是 **v1.1.5 正式版**（提交 `725c7fff5bbe856a7819d6691f7acedab0d6335a`）的**小更新版本**：为应用加入在线更新能力（GitHub 主源、AtomGit 镜像回退）并打通从构建到发布的自动化流水线，同时把窗口圆角改为 Win32 区域裁剪、关闭逐像素透明以降低渲染开销，另修复一批更新模块与窗口显示的缺陷。

## 版本信息

| 项目 | v1.1.10 | 说明 |
| --- | --- | --- |
| 面向用户版本 | `1.1.10` | 读自程序集 `AssemblyInformationalVersion`（`AppConstants.ProgramVersion`） |
| 程序集版本 | `1.1.10.0` | `AssemblyInfo.cs`，v1.1.5 为 `1.1.5.1`（在 `DynamicIsland.csproj`） |
| 采样模块 MonitorModule | `1.1.0.2` | 与 v1.1.5 一致，无 API 变更 |
| 运行依赖 | .NET 10 Desktop Runtime | 与 v1.1.5 一致，框架依赖发布 |

## 相较于 v1.1.5 的变化

### 新增功能

- **在线更新检查与下载**：新增 `IUpdateService` / `UpdateService`，优先请求 GitHub Releases latest，网络失败时自动回退 AtomGit（gitcode）镜像，两个源的字段差异在解析层归一。按 `System.Version` 比较版本、过滤预发布，只把安装包下载到系统临时目录并计算 SHA256（GitHub 提供摘要时一并校验），不自动安装、不替换任何现有文件。更新源地址、UA、超时均作为应用内常量集中维护。
- **设置页更新入口**：「关于」页新增「检查更新 / 下载安装包 / 打开下载目录」，带检查与下载状态提示和进度条；首次点击「打开下载目录」会自动创建尚不存在的目录。
- **配置版本与回滚**：`config.json` 引入 `config_version` 架构版本。迁移只删除已知下线键（如 `fullscreen_hide`）、保留未知键；当配置版本号高于当前程序（来自更新版本）时整份跳过——不删键、不回写版本，保证回滚到旧版程序后旧代码仍能读到它认识的全部键。新增 `BackupForUpgrade()` 升级前备份接口。
- **自动发布流水线**：新增 GitHub Actions 工作流，仅在 `master` 分支的 push 上执行（手动触发也限定 master）。从 `AssemblyInfo.cs` 读取版本，编译发布后注入版本号调用 Inno Setup 打包，计算 SHA256、生成 manifest，创建或更新 GitHub Release 上传安装包与清单。

### 交互与界面调整

- **版本号统一权威源**：程序集版本、文件版本、面向用户版本集中到 `AssemblyInfo.cs`，`csproj` 关闭对应特性的自动生成，`AppConstants.ProgramVersion` 改为运行时读取程序集信息，不再单独维护字符串。
- **窗口圆角改由区域裁剪**：圆角从逐像素透明改为 `CreateRoundRectRgn` + `SetWindowRgn` 裁剪实现，关闭 `AllowsTransparency` 后圆角保持不变，窗口走硬件加速，不再有逐像素透明带来的软件渲染开销。裁剪区按绘制外框的实际范围计算（垂直居中、向下向右取整、椭圆按直径传入），不再裁掉下缘/右缘或出现圆角不一致。
- **收进托盘改用空窗口区域**：禁用透明后 `Opacity=0` 不再生效，收起托盘时改以空矩形窗口区域实现真正隐形（保留 HWND 供第二实例激活），恢复时重建圆角区域；收起期间列数或 DPI 变化不会把窗口重新显示出来。
- **托盘图标改为程序内嵌入资源**：`island.ico` 作为 WPF 嵌入资源打包进程序集，用带程序集名的 pack URI 读取，不再依赖外挂 `Resources` 目录；安装包相应移除 `Resources` 打包行。
- **安装包默认不带轮换图**：移除 `carousel` 的打包，安装后不再附带默认轮换图；图片目录由程序在运行时自建，属于用户数据，升级与卸载都不改动。
- **安装包脚本改造**：版本号改为构建时注入，所有路径改为相对路径以适配 CI，产物名带版本号便于多版本下载与回滚；AppId 与安装目录保持不变以维持就地覆盖升级；新增 `CloseApplications` / `RestartApplications`，升级时自动关闭并重启占用文件的程序。

### Bug 修复

- 修复设置窗口崩溃：更新进度条 `ProgressBar.Value` 默认按 TwoWay 绑定，而 `UpdateProgress` 为只读属性，打开设置窗口时 WPF 回写抛 `InvalidOperationException`；现放开相关属性 setter 并给进度条绑定显式加 `Mode=OneWay`。
- 修复 `CreateRoundRectRgn` 的 DLL 名误写为 `user32.dll`（实为 GDI 函数在 `gdi32.dll`），窗口圆角裁剪时抛 `EntryPointNotFoundException` 且被捕获吞掉、长期未暴露。
- 修复窗口区域裁剪未对准实际绘制外框：原来按窗口左上角起、高度只取可见高度、宽度再缩 2 DIP，且把圆角椭圆参数当成半径传（实为直径），导致下缘/右缘被裁、圆角只有绘制外框的一半。
- 修复首次点击「打开下载目录」时目录不存在导致 ShellExecute 抛异常被吞、点击无反应的问题。
- 修复收进托盘后遮罩背景残留：关闭透明后窗口非 layered，`Opacity=0` 无法隐形，改用空窗口区域。

## 升级说明

- 从 v1.1.5 直接覆盖安装即可：AppId 与安装目录未变，`config.json` 新增 `config_version` 键且旧配置会被自动迁移，无需手动修改；`carousel` 图片与 `Logs` 日志属用户数据，升级与卸载都不改动。
- 本次改动引入在线更新能力，检查与下载由用户在「关于」页主动触发，不会自动安装或替换文件；如需手动运行下载的安装包，请先关闭正在运行的灵动岛。
- 从源码运行：`dotnet build PidanUI-Hardware-Dynamic-Island-DotNet.slnx -c Release`，克隆请使用 `git clone --recurse-submodules` 以拉取 `MonitorModule` 子模块。

## 已知限制

- 初始位置按主屏居中并可自由拖动到任意显示器；显示器分辨率/缩放变化时会重算缩放并把窗口夹回可见虚拟屏幕区域，但不会按每块显示器记忆各自的位置。
- 开启置顶时独占全屏游戏仍可能压过胶囊，关闭置顶则全屏应用会正常遮挡。
- GPU 利用率按物理适配器逐卡采样（DXGI 枚举顺序），多显卡可切换显示，PDH `GPU Engine` 计数器缺失时静默降级为“—”，不读取温度或调用厂商驱动。
- 网速排除回环、虚拟、隧道与未连接网卡，只统计 IPv4。
- 本项目只提供 64 位（win-x64）版本，不面向 32 位系统。
- 在线更新只下载安装包到临时目录并提示用户，不自动执行安装；自动安装环节由 Inno Setup 侧配合完成。

## 下载

- 安装程序：见本 Release 下方附件（`PidanUI_DynamicIsland_Installer_1.1.10.exe`）。
- 校验清单：见本 Release 下方附件（`manifest.json`，含版本、SHA256、文件大小与下载地址）。
- 源代码：见本 Release 下方附件（Source Code）。

## 反馈渠道

- 反馈网站：<https://eggyui.mysxl.cn>
- GitHub issues：<https://github.com/PidanUI-Team/PidanUI-Hardware-Dynamic-Island-DotNet/issues/new>

反馈时建议附上程序生成的错误报告，便于定位机器差异。

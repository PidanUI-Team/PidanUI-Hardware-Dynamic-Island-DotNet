# AGENTS.md

本文件面向 AI 编码助理和贡献者。面向普通用户读者的项目介绍见 `README.md`。
改代码前先读本文件与 README 对应章节，不要凭记忆，也不要把同族项目（PidanUI 官网、PidanUI-Calc、EggyUI 各分支、Python 版灵动岛）的实现直接照搬过来——同族项目共用设计语言，但外壳、技术栈与发布链路不同。

## 项目定位

- PidanUI 硬件监控灵动岛（WPF 版），由 Python/tkinter 版 `PIDAN-UI-LINDONG-EGGY` 独立重写而来，不是逐行翻译。
- .NET 10 + C# 14 + WPF，双项目解决方案（`.slnx` 管理），仅支持 Windows x64，框架依赖发布（目标机需 .NET 10 Desktop Runtime）。
- `DynamicIsland` 为 WPF 应用界面层，**GPL v3**、禁止商业用途；`MonitorModule` 为独立采样类库，**MIT**。仓库 `PidanUI-Team/PidanUI-Hardware-Dynamic-Island-DotNet`。
- 当前版本 v1.1.10：版本号唯一权威源是 `DynamicIsland/AssemblyInfo.cs` 的 `AssemblyInformationalVersion`（面向用户版本，经 `AppConstants.ProgramVersion` 读取），`AssemblyVersion` / `AssemblyFileVersion` 为二进制版本。采样模块 `MonitorModule` 版本由自身仓库维护，不在本仓库改。

## 项目结构

```
PidanUI-Hardware-Dynamic-Island-DotNet/
├── LICENSE-DynamicIsland      # GPL v3 全文（界面模块）
├── README.md / AGENTS.md
├── .gitmodules                # MonitorModule 子模块指针
├── PidanUI-Hardware-Dynamic-Island-DotNet.slnx
├── PidanUI_DynamicIsland_Installer.iss   # Inno Setup 安装包脚本
├── .github/
│   ├── workflows/release.yml  # 发布流水线（仅 master 触发）
│   └── RELEASE_NOTES.md       # 当前版本 Release Notes，发布时作正文
├── MonitorModule/             # Git 子模块，MIT，PDH/Win32/WMI/WinRT 采样，零界面依赖（含 System.Management NuGet）
│   ├── ISamplingService.cs / SamplingService.cs
│   ├── GpuCatalog.cs / DeviceInfoService.cs
│   ├── Native/                # DxgiApi / PdhApi / PdhGpuProbe / SystemApi
│   └── Models/                # MetricKind / SampleSnapshot
└── DynamicIsland/             # WPF 主程序，AssemblyName=PidanUI_DynamicIsland
    ├── AssemblyInfo.cs        # 版本唯一权威源
    ├── App.xaml / App.xaml.cs # DI 注册、单实例互斥、全局异常钩子、启动收尾
    ├── app.manifest           # PerMonitorV2 DPI 感知
    ├── Models/                # AppConstants（尺寸/版本/更新源/config schema）、Formatting、UpdateInfo、主题相关
    ├── Native/WindowApi.cs    # 窗口相关 Win32 P/Invoke（LibraryImport）
    ├── Services/              # Config / Log / Photo / Theme / Tray / AutoStart / DpiScale / ErrorReport / Touch / Update
    │   └── Interfaces/        # 各服务接口，DI 面向接口注入
    ├── Themes/ThemeCatalog.cs
    ├── ViewModels/            # Island / MetricColumn / MetricToggle / Settings / Report
    ├── Views/                 # IslandWindow / SettingsWindow / ReportWindow
    │   ├── Controls/RingGauge.cs
    │   └── Converters/
    ├── Resources/             # Styles.xaml、avatar.png、gear_sticker.png、island.ico（嵌入资源）
    └── carousel/              # 轮换图目录占位（.gitkeep），实际图片为用户数据，不随程序打包
```

## 子模块约束

- `MonitorModule` 是 Git 子模块，指向独立仓库 `PidanUI-Team/Hardware-Monitor-Module`，有自己的历史、版本与 MIT 许可。
- **不要在本仓库内直接修改 `MonitorModule` 内容**：改动提交到子模块自身仓库后再更新指针（`git add MonitorModule`）。直接改会导致子模块脏且无法作为指针推送。
- 克隆用 `git clone --recurse-submodules`，补拉用 `git submodule update --init --recursive`；同步上游用 `git submodule update --remote MonitorModule`。
- 系统 API 导入统一 `[LibraryImport]`；采样模块已引入 NuGet 依赖（亮度用 `System.Management` 走 WMI、蓝牙/Wi‑Fi 用 WinRT 无线电投影，故关闭裁剪/AOT）且零界面依赖，GPU 按 DXGI 物理适配器逐卡读 PDH `GPU Engine`，不依赖厂商驱动、不读温度，无有效数据返回 `null`（界面显示“—”）。

## 设计契约与不可变更约束

改动界面、采样、配置或发布链路时，以下行为基线必须维持；破坏前先更新用例并重新比对。

**窗口与圆角**
- 主胶囊为无边框圆角窗，圆角由 Win32 窗口区域裁剪实现（`CreateRoundRectRgn` + `SetWindowRgn`），**不依赖逐像素透明**；`AllowsTransparency=False` 走硬件加速，改回 True 会重新引入软件渲染开销。
- 区域裁剪按绘制外框的实际范围计算：外框在窗口内垂直居中，裁剪区向下/右外扩，圆角椭圆参数是**直径**（`CornerRadius*fit*2`）不是半径；`CreateRoundRectRgn` / `CreateRectRgn` / `DeleteObject` 在 `gdi32.dll`，误写成 `user32.dll` 会抛 `EntryPointNotFoundException`（曾被 catch 吞掉，务必保持正确 DLL）。
- 收进托盘时用 `CreateRectRgn(0,0,0,0)` + `SetWindowRgn` 清空窗口区域实现真正隐形——关掉 `AllowsTransparency` 后窗口非 layered，`Opacity=0` 不再有效；恢复时重建圆角区域，并用 `_collapsed` 守卫让区域更新在收起期间跳过。
- 高 DPI 感知由 `app.manifest` 声明（PerMonitorV2），不在代码里手动调进程级 API；显示设置/DPI 变化或窗口跨屏时重新算缩放、把窗口夹回可见虚拟屏幕区域、重建圆角区域。

**版本与发布**
- 版本号只改 `AssemblyInfo.cs` 三处特性，`csproj` 已关闭对应特性的自动生成（避免 CS0579）；README 里的版本单独维护。改 `nuxt.config` 之类配置需 `nuxt prepare` 那条不适用本项目，但改 `.csproj` 后要能干净构建。
- 发布流水线 `.github/workflows/release.yml` **仅在 `master` 分支 push 触发**（`workflow_dispatch` 也强制 `if: github.ref == 'refs/heads/master'`）。从 `AssemblyInfo.cs` 提取版本 → `dotnet publish` → 注入 `/DMyAppVersion` 调用 Inno Setup → 算 SHA256 + 生成 `manifest.json` → `gh release create/edit/upload` 上传安装包与清单。
- Release 正文取 `.github/RELEASE_NOTES.md`（`--notes-file`），标题只写版本号 tag；tag 已存在时 `upload --clobber` + `edit` 同步标题与正文，重跑 Notes 也能生效。
- **Release Notes 只写「上一个已发布版本 → 本版本」的最终形态差异**，不要把开发过程中的中间状态带进去。对比基线是上一个已发布版本（含 rc）：只有基线里已经存在的缺陷，才允许写进「修复」段；本版本内首次引入、随后又被本版本某个提交改掉的功能，**只写它的最终实现**，不要写「修复 XXX」——否则等于宣称旧版本带着一个它从未发布过的 Bug（例如本版新增某设置项，中间提交里修过它的默认值，Notes 只描述这个设置项的最终行为）。
- CI 选用 Inno Setup 6/7：runner 预装 6.7.1 或 choco 装 6 都**不附带** `Languages\ChineseSimplified.isl`，iss 第 46 行用 `compiler:Languages\ChineseSimplified.isl` 引用该路径，故编译前必须有「部署简体中文语言文件」步骤把简中 .isl 下载到所选编译器 Languages 目录。删该步骤 CI 会在 `[Languages]` 处中止。
- iss 的 `AppId` 与 `DefaultDirName` 是就地覆盖升级的根基，**跨版本必须保持不变**；产物名带版本号；`CloseApplications` / `RestartApplications` 支撑静默升级（`/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /FORCECLOSEAPPLICATIONS`，不传 `/NORESTARTAPPLICATIONS` 则装完拉起）。安装默认不带轮换图，`carousel` 与 `config.json` / `Logs` 属用户数据，不随升级/卸载改动。托盘图标用程序内嵌资源，**不要恢复 iss 的 `Resources` 打包行**。

**更新模块与配置兼容**
- 在线更新源是应用内常量：主源 GitHub Releases latest，失败自动回退 AtomGit（gitcode）镜像，也可由 `update_source` 指定单一源；两源字段差异（AtomGit 的 tag/prerelease/assets 可空）在解析层归一。按 `System.Version` 比较、过滤 prerelease，安装包下载到临时目录并算 SHA256：优先比对附件 `digest`，缺失时读发布里的 `manifest.json`（流水线写入 `installer` / `sha256`，安装包名不符即忽略），不符即删包换源。
- 安装复用 iss 的静默参数（`AppConstants.InstallerSilentArguments`，不传 `/NORESTARTAPPLICATIONS`，装完由安装器拉起）：设置页「立即更新」拉起后主程序必须退出并释放单实例互斥体；启动时自动更新只在「安装器登记的目录」内运行（HKCU 卸载项 `InstallLocation` 与当前目录一致），便携版一律跳过，且只安装校验通过的包。
- `config.json` 有 `config_version` 架构版本：低于当前值按版本顺序迁移，只删已知下线键（如 `fullscreen_hide`）、保留未知键、写回新版本号；**高于当前值（来自更新版本）时整份跳过**——不删键、不回写版本，保证回滚到旧版程序后仍能读到它认识的全部键。升级前走 `BackupForUpgrade()` 备份。
- 设置窗口更新进度条等只读属性绑定必须 `Mode=OneWay`；状态码属性 setter 不可为 `private set`（`ProgressBar.Value` 默认 TwoWay 会回写只读属性抛 `InvalidOperationException`，曾导致设置窗口崩溃）。首次点「打开下载目录」要先 `Directory.CreateDirectory` 再打开。

**性能基线（与 Python 版的核心差异，勿重蹈）**
- Python 版 `dynamic_island.py` 因模块级全局位图缓存只增不减、每次开/重建设置面板都新建一批 `PhotoImage` 塞进缓存，内存从 60MB 飙到 270MB+ 且不回落；WPF 版依赖 GPU 位图缓存 + GC 托管资源，内存稳定 40~50MB。改造界面时不要引入「每次交互重建整页位图并无上限缓存」的模式。
- 读数格式化零堆分配：`Formatting` 的 `Percent` / `Speed` / `Battery` / `Network` 用 `Span<char>` + `stackalloc char[32]`，内容未变时不重建字符串、不发通知，NaN 等退化占位符“—”。
- `RingGauge` 缓存并冻结圆弧几何体，仅值/圆心/半径变化时重建，比值变化 <0.002 跳过通知与重绘；可用 GPU 集合首帧确定后固定。
- `MonitorModule` 的 PDH 解析用 `Span`、聚合表与缓冲复用；停止/冻结/释放在锁外等待后台循环退出（最多 2 秒），切换间隔先等旧循环退出再启动，避免新旧 `PeriodicTimer` 并存。
- 日志与配置写盘走独立单线程队列，UI 只入队/序列化快照，退出时等待刷完；配置临时文件替换写回。

**交互语义**
- 默认不置顶；关闭置顶时全屏应用自然盖住胶囊，无单独的全屏自动隐藏开关，旧 `fullscreen_hide` 配置启动时删除。
- 「置顶灵动岛」「开机自启动」等开关状态写 `config.json`（不写注册表）；旧 VBS 自启迁移为启动文件夹 `.lnk`，避免双启。
- 单实例用命名 Mutex；第二实例经 `AllowSetForegroundWindow` 授权后通知主实例，主实例 `BringToFront`（最小化先 SW_RESTORE）置前。置顶窗口同样要 `SetForegroundWindow` 才真正激活。
- 收进托盘时监控模块 `Freeze()`（只停 `PeriodicTimer`，不释放 PDH 句柄、不改写缓存，恢复成本极低）并冻结图片背景；`Resume()` 只对冻结前确实在运行的实例生效，恢复时清空 CPU/网速差分基准避免尖峰。
- 不可恢复异常不闪退：监控冻结析构、读数定格、窗口从托盘恢复显示，询问是否重启（「静默重启」跳过询问）；重启前释放单实例互斥体保证新进程接替。
- DEBUG 专属「调试功能」折叠菜单（`#if DEBUG`，Release 不含）：手动抛测试异常、触发不可恢复异常（托管 `OutOfMemoryException`，不真申请内存）、冻结/恢复采样。

## 工作流

- **不要直接向 `master` 推送或提交**：`master` 只接受 PR 合并。改动一律新建功能/修复分支（如 `feat/v1.2-release`、`fix/<简述>`）在分支上提交、推送分支后走 PR；若已在非 `master` 工作分支，就在当前分支提交。
- 中文提交信息，带 `feat:` / `fix:` / `style:` / `refactor:` / `chore:` / `docs:` 前缀；正文写「为什么这么做、影响面是什么」，不复述 diff；不要用反引号包代码片段。
- 用 `git add <具体文件>`，不要把无关改动混进提交；不要提交 `.nuxt/`、`.output/`、`.data/`、`*.log`、`bin/`、`obj/`、`artifacts/` 等产物/缓存/临时文件。
- 验证：`dotnet build PidanUI-Hardware-Dynamic-Island-DotNet.slnx -c Release` **零错误零警告**，这是发版前唯一的构建校验；每个提交都要能独立构建通过。iss 用 Inno Setup 7 本地编译验证（`ISCC.exe` 在 `E:\Program Files\Inno Setup 7`），Git Bash 传 `/D` 参数需 `MSYS_NO_PATHCONV=1` 否则被当路径转换。
- 注释用中文、`// ====` 分节横幅，只解释「为什么」，不复述代码；简单类型显式声明，长复杂类型保留 `var`。
- 站内/外链与文案集中在 `AppConstants`（仓库地址、反馈渠道、邮箱列表）；改文案只改数据/常量文件，不动版式。

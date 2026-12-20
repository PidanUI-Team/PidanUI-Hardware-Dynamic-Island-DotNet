using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DynamicIsland.Models;
using DynamicIsland.Services.Interfaces;
using MonitorModule.Models;

namespace DynamicIsland.ViewModels;

/// <summary>设置面板状态：所有业务命令复用主 VM，关闭命令只作用于面板。</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private static readonly IReadOnlyDictionary<MetricKind, string> MetricLabels =
        new Dictionary<MetricKind, string>
        {
            [MetricKind.Cpu] = "CPU 占用",
            [MetricKind.Memory] = "内存占用",
            [MetricKind.Gpu] = "GPU 占用",
            [MetricKind.Disk] = "磁盘占用",
            [MetricKind.Battery] = "电池状态",
            [MetricKind.Network] = "实时网速",
            [MetricKind.Volume] = "音量",
            [MetricKind.Brightness] = "屏幕亮度",
            [MetricKind.Bluetooth] = "蓝牙",
            [MetricKind.Wifi] = "Wi-Fi",
        };

    private readonly IslandViewModel _island;
    private readonly IUpdateService _update;
    private readonly IConfigService _config;
    private readonly ILogService _log;
    private readonly PropertyChangedEventHandler _onIslandPropertyChanged;

    public SettingsViewModel(IslandViewModel island, IUpdateService update, IConfigService config, ILogService log)
    {
        _island = island;
        _update = update;
        _config = config;
        _log = log;
        // ==== 共享状态同步 ====
        // 面板与主窗共用 IslandViewModel，后台采样或右键操作后必须通知面板刷新。
        // 面板关闭时由 Detach() 退订，避免每次打开都向长生命周期的主 VM 挂一个新处理器。
        _onIslandPropertyChanged = OnIslandPropertyChanged;
        _island.PropertyChanged += _onIslandPropertyChanged;

        MetricOptions = MetricLabels
            .Select(pair => new MetricToggleViewModel(
                pair.Key,
                pair.Value,
                () => _island.IsMetricEnabled(pair.Key),
                enabled => _island.SetMetricEnabled(pair.Key, enabled),
                // 不可用的监控项（台式机无电池、无亮度控制、无蓝牙/无线网卡）开关置灰。
                () => _island.IsMetricSupported(pair.Key)))
            .ToArray();
    }

    /// <summary>设置窗口关闭时调用，退订主 VM 的属性通知。</summary>
    public void Detach() => _island.PropertyChanged -= _onIslandPropertyChanged;

    private void OnIslandPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        switch (args.PropertyName)
        {
            case nameof(IslandViewModel.Palette):
                OnPropertyChanged(nameof(Palette));
                OnPropertyChanged(nameof(SelectedThemeIndex));
                break;
            case nameof(IslandViewModel.RefreshSeconds):
                OnPropertyChanged(nameof(RefreshIndex));
                break;
            case nameof(IslandViewModel.IslandScale):
                OnPropertyChanged(nameof(SelectedIslandScaleIndex));
                break;
            case nameof(IslandViewModel.PhotoIntervalSeconds):
                OnPropertyChanged(nameof(PhotoIntervalText));
                break;
            case nameof(IslandViewModel.PhotoAutoRotation):
                OnPropertyChanged(nameof(PhotoAutoRotationDisabled));
                OnPropertyChanged(nameof(CanEditPhotoInterval));
                break;
            case nameof(IslandViewModel.PhotoRandom):
                OnPropertyChanged(nameof(PhotoRandom));
                break;
            case nameof(IslandViewModel.PhotoOn):
                OnPropertyChanged(nameof(PhotoOn));
                OnPropertyChanged(nameof(CanChangeTheme));
                break;
            case nameof(IslandViewModel.AutoStart):
                OnPropertyChanged(nameof(AutoStart));
                break;
            case nameof(IslandViewModel.IsTopmost):
                OnPropertyChanged(nameof(IsTopmost));
                break;
            case nameof(IslandViewModel.SilentRestart):
                OnPropertyChanged(nameof(SilentRestart));
                break;
            case nameof(IslandViewModel.MetricFlagsRevision):
            case nameof(IslandViewModel.HasBattery):
                foreach (MetricToggleViewModel option in MetricOptions)
                {
                    option.Refresh();
                }
                break;
            case nameof(IslandViewModel.SelectedGpuIndex):
                OnPropertyChanged(nameof(SelectedGpuComboIndex));
                break;
            case nameof(IslandViewModel.UsableGpuIndices):
                OnPropertyChanged(nameof(GpuDisplayItems));
                OnPropertyChanged(nameof(SelectedGpuComboIndex));
                break;
        }
    }

    public event Action? CloseRequested;

    public IReadOnlyList<ThemeOption> Themes => _island.ThemeItems();
    public int[] RefreshRates => [1, 2, 5];
    public IReadOnlyList<MetricToggleViewModel> MetricOptions { get; }

    /// <summary>
    /// GPU 显示下拉项：首项为"全部（取最大）"，其后只列出采样能正常工作的卡。
    /// DXGI 目录里的同名降级卡（PDH 无引擎实例）不展示，避免选了却一直显示"—"。
    /// 单卡机器也保留首项，便于在"自动"与"指定该卡"之间切换。
    /// </summary>
    public IReadOnlyList<string> GpuDisplayItems
    {
        get
        {
            var items = new List<string> { "全部（取最大）" };
            IReadOnlyList<string> names = _island.GpuNames;
            IReadOnlyList<int> usable = _island.UsableGpuIndices;
            bool multi = usable.Count > 1;
            foreach (int index in usable)
            {
                if (index < 0 || index >= names.Count)
                {
                    continue;
                }
                items.Add(multi ? $"GPU {index} · {names[index]}" : names[index]);
            }
            return items;
        }
    }

    /// <summary>
    /// 下拉选中项与目录索引的映射：位置 0 → -1（全部），位置 k → UsableGpuIndices[k-1]。
    /// 映射随有效卡集合变化，不能再用"索引+1"直接换算。
    /// </summary>
    public int SelectedGpuComboIndex
    {
        get
        {
            int selected = _island.SelectedGpuIndex;
            if (selected < 0)
            {
                return 0;
            }

            IReadOnlyList<int> usable = _island.UsableGpuIndices;
            for (int i = 0; i < usable.Count; i++)
            {
                if (usable[i] == selected)
                {
                    return i + 1;
                }
            }
            return 0; // 选中项已不在可用列表时回退到"全部"
        }
        set
        {
            // 列表重建期间 ComboBox 会先写回 -1（无选中），不能当成"选了全部"，
            // 否则每次刷新可选卡集合都会把用户指定的 GPU 静默重置成"全部（取最大）"。
            if (value < 0)
            {
                return;
            }

            int index;
            if (value == 0)
            {
                index = -1;
            }
            else
            {
                IReadOnlyList<int> usable = _island.UsableGpuIndices;
                if (value - 1 >= usable.Count)
                {
                    return;
                }
                index = usable[value - 1];
            }

            if (index != _island.SelectedGpuIndex)
            {
                _island.SelectGpuCommand.Execute(index);
            }
        }
    }

    public ThemePalette Palette => _island.Palette;
    public string ProgramVersion => AppConstants.ProgramVersion;

    public int SelectedThemeIndex
    {
        get
        {
            string key = CurrentThemeKey;
            for (int i = 0; i < Themes.Count; i++)
            {
                if (Themes[i].Key == key)
                {
                    return i;
                }
            }

            return -1;
        }
        set
        {
            if (value >= 0 && value < Themes.Count)
            {
                SetThemeCommand.Execute(Themes[value].Key);
            }
        }
    }

    public string CurrentThemeKey
    {
        get => _island.ThemeItems().Any(item => item.Key == _island.Palette.Key)
            ? _island.Palette.Key
            : "dark";
    }

    /// <summary>下拉框用索引绑定，避免 int 项与 SelectedValue 的类型不匹配。</summary>
    public int RefreshIndex
    {
        get
        {
            int index = Array.IndexOf(RefreshRates, _island.RefreshSeconds);
            return index < 0 ? 0 : index;
        }
        set
        {
            int[] rates = RefreshRates;
            if (value >= 0 && value < rates.Length)
            {
                SetRefreshRateCommand.Execute(rates[value]);
            }
        }
    }

    /// <summary>手动输入秒数；非法输入在失焦时回退到当前有效值。</summary>
    public string PhotoIntervalText
    {
        get => _island.PhotoIntervalSeconds.ToString();
        set
        {
            if (int.TryParse(value, out int seconds))
            {
                seconds = Math.Clamp(seconds, 5, 3600);
                if (seconds != _island.PhotoIntervalSeconds)
                {
                    SetPhotoIntervalCommand.Execute(seconds);
                }
            }

            // 无论输入是否合法，都把文本框拉回存储值。
            OnPropertyChanged(nameof(PhotoIntervalText));
        }
    }

    public bool PhotoOn
    {
        get => _island.PhotoOn;
        set => TogglePhotoModeCommand.Execute(value);
    }

    /// <summary>界面使用反向语义：「禁用自动轮换」勾选后禁用间隔编辑。</summary>
    public bool PhotoAutoRotationDisabled
    {
        get => !_island.PhotoAutoRotation;
        set => SetPhotoAutoRotationCommand.Execute(!value);
    }

    public bool CanEditPhotoInterval => !PhotoAutoRotationDisabled;

    /// <summary>随机轮换：开启后下一张轮换图从其余图片中随机选取。</summary>
    public bool PhotoRandom
    {
        get => _island.PhotoRandom;
        set => SetPhotoRandomCommand.Execute(value);
    }

    public bool CanChangeTheme => _island.CanChangeTheme;

    /// <summary>
    /// 「灵动岛大小」下拉的显示文案：直接由 AppConstants.IslandScaleOptions 生成，
    /// 以后增减档位只改那一个数组，不会出现文案与倍率错位。
    /// </summary>
    public IReadOnlyList<string> IslandScaleLabels { get; } =
        AppConstants.IslandScaleOptions.Select(scale => $"{scale:0.##}x").ToArray();

    /// <summary>下拉用索引绑定：索引 → 倍率，避免直接绑 double 时出现格式与相等性歧义。</summary>
    public int SelectedIslandScaleIndex
    {
        get
        {
            int index = Array.IndexOf(AppConstants.IslandScaleOptions, _island.IslandScale);
            return index < 0 ? 0 : index;
        }
        set
        {
            if (value >= 0 && value < AppConstants.IslandScaleOptions.Length)
            {
                _island.SetIslandScaleCommand.Execute(AppConstants.IslandScaleOptions[value]);
            }
        }
    }

    public bool AutoStart
    {
        get => _island.AutoStart;
        set
        {
            if (value != _island.AutoStart)
            {
                ToggleAutoStartCommand.Execute(null);
            }
        }
    }

    /// <summary>
    /// 控制主胶囊窗口的 Topmost 状态，直接同步到共享 VM。
    /// 默认关闭；需要全屏应用自动盖住胶囊时保持关闭即可。
    /// </summary>
    public bool IsTopmost
    {
        get => _island.IsTopmost;
        set => _island.IsTopmost = value;
    }

    /// <summary>出错时跳过询问直接重启；关闭时由用户决定重启还是退出。</summary>
    public bool SilentRestart
    {
        get => _island.SilentRestart;
        set => _island.SilentRestart = value;
    }

    public ICommand SetThemeCommand => _island.SetThemeCommand;
    public ICommand SetRefreshRateCommand => _island.SetRefreshRateCommand;
    public ICommand SetPhotoIntervalCommand => _island.SetPhotoIntervalCommand;
    public ICommand SetPhotoAutoRotationCommand => _island.SetPhotoAutoRotationCommand;
    public ICommand SetPhotoRandomCommand => _island.SetPhotoRandomCommand;
    public ICommand TogglePhotoModeCommand => _island.TogglePhotoModeCommand;
    public ICommand ToggleAutoStartCommand => _island.ToggleAutoStartCommand;
    public ICommand UploadPhotosCommand => _island.UploadPhotosCommand;
    public ICommand CollapseToTrayCommand => _island.CollapseToTrayCommand;
    public ICommand ExitCommand => _island.ExitCommand;

    [RelayCommand]
    private void OpenRepository()
    {
        try
        {
            Process.Start(new ProcessStartInfo(AppConstants.RepositoryUrl) { UseShellExecute = true });
        }
        catch
        {
            // 浏览器不可用时静默失败，不影响设置面板。
        }
    }

    // ==== 在线更新 ====
    private string _updateStatus = "尚未检查更新";
    private bool _isCheckingUpdate;
    private bool _isDownloadingUpdate;
    private bool _isInstallingUpdate;
    private int _updateProgress;
    private string? _downloadedInstaller;
    // 已下载安装包对应的 tag：只有与最近一次检查命中同一个版本时才允许复用，
    // 否则检查到 v1.2.2 却静默安装了残留的 v1.2.1 安装包。
    private string? _downloadedReleaseTag;
    // 最近一次成功的检查结果：下载直接复用，不再下载前重查一遍。
    private UpdateCheckResult? _lastCheck;
    // 检查与下载各自的取消源：关闭设置窗时一并取消，避免后台还在跑十几秒的网络请求。
    private CancellationTokenSource? _checkCts;
    private CancellationTokenSource? _downloadCts;

    /// <summary>安装程序已拉起：主程序需要退出并释放单实例互斥体，等安装器装完自行拉起新版本。</summary>
    public event Action? UpdateInstallStarted;

    /// <summary>窗口关闭时调用：取消仍在进行的检查与下载。</summary>
    public void CancelPendingOperations()
    {
        _checkCts?.Cancel();
        _downloadCts?.Cancel();
    }

    public string UpdateStatus
    {
        get => _updateStatus;
        set => SetProperty(ref _updateStatus, value);
    }

    public bool IsCheckingUpdate
    {
        get => _isCheckingUpdate;
        set
        {
            if (SetProperty(ref _isCheckingUpdate, value))
            {
                NotifyUpdateAvailability();
            }
        }
    }

    public bool IsDownloadingUpdate
    {
        get => _isDownloadingUpdate;
        set
        {
            if (SetProperty(ref _isDownloadingUpdate, value))
            {
                NotifyUpdateAvailability();
            }
        }
    }

    public bool IsInstallingUpdate
    {
        get => _isInstallingUpdate;
        set
        {
            if (SetProperty(ref _isInstallingUpdate, value))
            {
                NotifyUpdateAvailability();
            }
        }
    }

    public int UpdateProgress
    {
        get => _updateProgress;
        set => SetProperty(ref _updateProgress, value);
    }

    /// <summary>检查 / 下载 / 安装任一进行中时锁住更新源下拉与各入口，避免并发改写同一批安装包。</summary>
    public bool IsUpdateBusy => IsCheckingUpdate || IsDownloadingUpdate || IsInstallingUpdate;

    /// <summary>「立即更新」入口：已检查到新版本且没有其他更新操作在跑。</summary>
    public bool CanInstallUpdate => _lastCheck is { HasUpdate: true } && !IsUpdateBusy;

    /// <summary>进度条只在真正传输字节的阶段显示；纯检查阶段显示空进度条会让人以为卡住了。</summary>
    public bool ShowUpdateProgress => IsDownloadingUpdate || IsInstallingUpdate;

    /// <summary>更新源下拉文案；顺序必须与 AppConstants.UpdateSourceOptions 一致。</summary>
    public IReadOnlyList<string> UpdateSourceLabels { get; } = ["自动（GitHub 优先）", "GitHub", "AtomGit 镜像"];

    public int SelectedUpdateSourceIndex
    {
        get
        {
            int index = Array.IndexOf(AppConstants.UpdateSourceOptions, _config.UpdateSource);
            return index < 0 ? 0 : index;
        }
        set
        {
            if (value < 0 || value >= AppConstants.UpdateSourceOptions.Length)
            {
                return;
            }

            UpdateSourcePreference source = AppConstants.UpdateSourceOptions[value];
            if (source == _config.UpdateSource)
            {
                return;
            }

            _config.SetUpdateSource(source);
            // 换源后旧的检查结果和安装包都属于上一个源：继续用会让「立即更新」下载到与当前源不符的包。
            _lastCheck = null;
            _downloadedInstaller = null;
            _downloadedReleaseTag = null;
            UpdateStatus = "更新源已切换，请重新检查更新";
            NotifyUpdateAvailability();
        }
    }

    /// <summary>启动时自动检查版本、下载并通过静默安装完成升级（会重启灵动岛）。</summary>
    public bool AutoUpdate
    {
        get => _config.AutoUpdate;
        set
        {
            if (value != _config.AutoUpdate)
            {
                _config.SetAutoUpdate(value);
                OnPropertyChanged();
            }
        }
    }

    private void NotifyUpdateAvailability()
    {
        OnPropertyChanged(nameof(IsUpdateBusy));
        OnPropertyChanged(nameof(CanInstallUpdate));
        OnPropertyChanged(nameof(ShowUpdateProgress));
    }

    /// <summary>
    /// 检查更新：仅查询版本，不自动下载、不安装。所选链路全部失败时把错误呈现在状态里。
    /// </summary>
    [RelayCommand]
    private async Task CheckUpdateAsync()
    {
        if (IsCheckingUpdate)
        {
            return;
        }

        IsCheckingUpdate = true;
        UpdateStatus = "正在检查更新…";
        // 每条命令独占一个取消源；重复点击被 IsCheckingUpdate 挡住，这里只负责窗口关闭时能中断。
        using CancellationTokenSource cts = new();
        _checkCts = cts;
        try
        {
            UpdateCheckResult result = await _update.CheckAsync(_config.UpdateSource, cts.Token).ConfigureAwait(true);
            if (result.Error is not null)
            {
                // 检查失败不能再留着上一轮的结果：否则「立即更新」会拿旧版本继续可用，误导用户。
                _lastCheck = null;
                UpdateStatus = $"检查失败：{result.Error}";
                return;
            }

            // 缓存带 release 的结果供下载复用；纯失败的结果不缓存，下次仍会重新检查。
            _lastCheck = result.Release is not null ? result : null;

            if (result.HasUpdate)
            {
                UpdateStatus = $"发现新版本 {result.LatestVersion}（来源 {result.Source}），可下载安装包或直接更新";
            }
            else
            {
                UpdateStatus = result.Release is null
                    ? "未获取到版本信息"
                    : $"已是最新版本（{result.Release.TagName}）";
            }
        }
        catch (OperationCanceledException)
        {
            // 用户关掉了设置窗：不当失败处理，也不缓存半途结果。
            _lastCheck = null;
            UpdateStatus = "已取消检查更新";
        }
        catch (Exception ex)
        {
            _log.Error("检查更新失败", ex);
            UpdateStatus = $"检查失败：{ex.Message}";
        }
        finally
        {
            if (ReferenceEquals(_checkCts, cts))
            {
                _checkCts = null;
            }
            IsCheckingUpdate = false;
            NotifyUpdateAvailability();
        }
    }

    /// <summary>
    /// 下载当前检查到的最新版本安装包到临时目录。只落盘、不执行安装，
    /// 下载完成后可用「立即更新」自动安装，也可手动运行安装包。
    /// </summary>
    [RelayCommand]
    private async Task DownloadUpdateAsync()
    {
        if (IsUpdateBusy)
        {
            return;
        }

        IsDownloadingUpdate = true;
        UpdateProgress = 0;
        UpdateStatus = "正在下载安装包…";
        // 新一轮下载开始就收回已下载入口：上一次的包可能已被本次替换或本次失败。
        _downloadedInstaller = null;
        _downloadedReleaseTag = null;
        using CancellationTokenSource cts = new();
        _downloadCts = cts;
        try
        {
            // 复用最近一次检查结果。下载前再查一遍有两个问题：镜像抖一下就把下载判死，
            // 且最坏要白花 4 个候选 × 15 秒；只有从未检查成功时才现查一次。
            UpdateCheckResult check = _lastCheck
                ?? await _update.CheckAsync(_config.UpdateSource, cts.Token).ConfigureAwait(true);
            if (check.Release is null)
            {
                UpdateStatus = $"下载失败：{check.Error ?? "未获取到版本信息"}";
                return;
            }

            // 冷启动直接下载时也要记住这次结果，否则下载完成后「立即更新」仍然点不动。
            _lastCheck = check;
            await EnsureInstallerAsync(check, cts.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            UpdateStatus = "已取消下载";
        }
        catch (Exception ex)
        {
            _log.Error("下载更新包失败", ex);
            UpdateStatus = $"下载失败：{ex.Message}";
        }
        finally
        {
            if (ReferenceEquals(_downloadCts, cts))
            {
                _downloadCts = null;
            }
            IsDownloadingUpdate = false;
        }
    }

    /// <summary>
    /// 立即更新：复用已下载的安装包或现下载，然后以静默参数拉起安装器并通知主程序退出。
    /// 安装器装完会自动拉起新版本，因此这里不做进程重启。
    /// </summary>
    [RelayCommand]
    private async Task InstallUpdateAsync()
    {
        if (!CanInstallUpdate || _lastCheck is null || IsDownloadingUpdate || IsInstallingUpdate)
        {
            return;
        }

        IsInstallingUpdate = true;
        UpdateStatus = "正在准备更新…";
        UpdateProgress = 0;
        using CancellationTokenSource cts = new();
        _downloadCts = cts;
        try
        {
            string? installer = await EnsureInstallerAsync(_lastCheck, cts.Token).ConfigureAwait(true);
            if (installer is null)
            {
                return;
            }

            _update.StartInstaller(installer);
            UpdateStatus = "安装程序已启动，灵动岛即将退出并完成升级…";
            UpdateInstallStarted?.Invoke();
        }
        catch (OperationCanceledException)
        {
            UpdateStatus = "已取消更新";
        }
        catch (Exception ex)
        {
            _log.Error("启动更新安装失败", ex);
            UpdateStatus = $"安装失败：{ex.Message}";
        }
        finally
        {
            if (ReferenceEquals(_downloadCts, cts))
            {
                _downloadCts = null;
            }
            IsInstallingUpdate = false;
        }
    }

    /// <summary>
    /// 取到可执行的安装包路径：同版本已下载且文件仍在时直接复用，否则重新下载。
    /// 失败时已写好状态文案并返回 null，调用方只需中止。
    /// </summary>
    private async Task<string?> EnsureInstallerAsync(UpdateCheckResult check, CancellationToken cancellationToken)
    {
        if (check.Release is null)
        {
            UpdateStatus = $"更新失败：{check.Error ?? "未获取到版本信息"}";
            return null;
        }

        if (_downloadedInstaller is not null
            && string.Equals(_downloadedReleaseTag, check.Release.TagName, StringComparison.Ordinal)
            && File.Exists(_downloadedInstaller))
        {
            UpdateStatus = $"使用已下载的安装包：{_downloadedInstaller}";
            return _downloadedInstaller;
        }

        UpdateProgress = 0;
        UpdateStatus = "正在下载安装包…";
        Progress<int> progress = new(value => UpdateProgress = value);
        UpdateDownloadResult result = await _update.DownloadAsync(check.Release, progress, cancellationToken)
            .ConfigureAwait(true);
        if (!result.Success || result.InstallerPath is null)
        {
            UpdateStatus = $"下载失败：{result.Error}";
            return null;
        }

        _downloadedInstaller = result.InstallerPath;
        _downloadedReleaseTag = check.Release.TagName;
        UpdateStatus = $"已下载到：{result.InstallerPath}；{result.ChecksumNote}";
        return result.InstallerPath;
    }

    /// <summary>在资源管理器中打开下载目录，方便用户找到安装包。</summary>
    [RelayCommand]
    private void OpenDownloadFolder()
    {
        try
        {
            // 未下载过安装包时目录尚不存在，先建好再打开，否则 ShellExecute 抛异常被吞掉。
            if (!Directory.Exists(_update.DownloadDirectory))
            {
                Directory.CreateDirectory(_update.DownloadDirectory);
            }
            Process.Start(new ProcessStartInfo(_update.DownloadDirectory)
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            _log.Warn($"打开下载目录失败：{ex.Message}");
        }
    }

    [RelayCommand]
    private void Close() => CloseRequested?.Invoke();
}

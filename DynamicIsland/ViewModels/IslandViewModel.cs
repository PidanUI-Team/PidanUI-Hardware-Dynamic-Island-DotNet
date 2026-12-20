using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DynamicIsland.Models;
using DynamicIsland.Services.Interfaces;
using DynamicIsland.Themes;
using MonitorModule;
using MonitorModule.Models;

namespace DynamicIsland.ViewModels;

/// <summary>主胶囊状态机：业务状态与命令集中于此，弹簧量留在视图。</summary>
public sealed partial class IslandViewModel : ObservableObject
{
    private readonly Dispatcher _ui;
    private readonly ISamplingService _sampling;
    private readonly IConfigService _config;
    private readonly IThemeService _theme;
    private readonly IPhotoService _photo;
    private readonly IScaleService _scale;
    private readonly IAutoStartService _autoStart;
    private readonly IErrorReportService _error;
    private readonly ILogService _log;
    private readonly ITrayService _tray;
    private readonly IDeviceInfoService _deviceInfo;
    private bool _isTopmost;
    private bool _silentRestart;
    // 上次生效的灵动岛倍率：配置变更时据此判断是否需要重算 Fit。
    private double _islandScale;
    private IReadOnlySet<MetricKind> _enabledMetrics;
    // 规范化写回配置会同步触发 OnConfigChanged：用标志挡住递归写回，只保留一次收敛。
    private bool _normalizingMetrics;
    // 后台采样频率快于 UI 消费能力时合并为一次 UI 刷新，避免 InvokeAsync 排队堆积。
    private readonly object _sampleGate = new();
    private bool _applyScheduled;

    public IslandViewModel(
        ISamplingService sampling,
        IConfigService config,
        IThemeService theme,
        IPhotoService photo,
        IScaleService scale,
        IAutoStartService autoStart,
        IErrorReportService error,
        ILogService log,
        ITrayService tray,
        IDeviceInfoService deviceInfo)
    {
        _ui = System.Windows.Application.Current.Dispatcher;
        _sampling = sampling;        _config = config;
        _theme = theme;
        _photo = photo;
        _scale = scale;
        _autoStart = autoStart;
        _error = error;
        _log = log;
        _tray = tray;
        _deviceInfo = deviceInfo;
        _isTopmost = config.Topmost;
        _silentRestart = config.SilentRestart;
        _islandScale = config.IslandScale;
        // 配置里的索引可能超出当前机器实际 GPU 数（换机 / 手工改配置），越界时回落到"全部取最大"。
        int storedGpuIndex = config.SelectedGpuIndex;
        selectedGpuIndex = storedGpuIndex < _deviceInfo.GpuNames.Count ? storedGpuIndex : -1;
        HasBattery = _sampling.GetBattery().Percent.HasValue;
        // 台式机（无电池）没有电池列、默认只有 5 列：自动补开音量列凑满 6 列上限。
        // 只在配置里从未写过音量开关、且机器确实有音频输出端点时生效，用户手动关掉后不会再被自动打开。
        if (!HasBattery
            && _sampling.IsMetricAvailable(MetricKind.Volume)
            && _config.GetMetricSetting(MetricKind.Volume) is null)
        {
            _config.SetMetricEnabled(MetricKind.Volume, true);
        }

        _enabledMetrics = ReadUsableMetrics();
        _sampling.SetEnabledMetrics(_enabledMetrics);

        _sampling.SampleUpdated += OnSampleUpdated;
        _sampling.MonitorFaulted += OnMonitorFaulted;
        _sampling.AvailabilityChanged += OnAvailabilityChanged;
        _theme.ThemeChanged += OnThemeChanged;
        _photo.Changed += OnPhotoChanged;
        _photo.FilesChanged += OnPhotoFilesChanged;
        _config.Changed += OnConfigChanged;

        BuildColumns();
        ApplyTheme();

        _photo.Scan();
        // 无图时 Scan 已把服务置为未启用；这里不再写回配置，
        // 避免“已启用轮换但目录暂时为空”的设置在启动时被静默改成 photos:false。
        if (_config.Photos && _photo.HasPhotos)
        {
            _theme.LockDark();
            _photo.SetEnabled(true);
        }

        ApplyPhoto();
        RefreshSeconds = _config.RefreshInterval;
        _sampling.Interval = TimeSpan.FromSeconds(RefreshSeconds);
        PhotoIntervalSeconds = _config.PhotoInterval;
        AutoStart = _autoStart.IsEnabled;

        UpdateScale();
        RefreshUsableGpuIndices();
        EnsureGpuSelectionUsable();
        ApplyValues();
        _log.Info($"监控初始化完成，显示 {Columns.Count} 列，启用项：{string.Join(",", _enabledMetrics)}");
    }

    // ==== 供视图订阅的动作 ====
    public event Action? OpenSettingsRequested;
    public event Action? UploadRequested;
    public event Action? ExitRequested;
    public event Action? HideRequested;
    public event Action? ShowRequested;
    public event Action? ResetPositionRequested;

    public ObservableCollection<MetricColumnViewModel> Columns { get; } = [];

    public IReadOnlyList<ThemeOption> ThemeItems() => _theme.Themes;

    /// <summary>当前生效的主题键；轮换图锁定深色时对勾应指向深色而非用户偏好。</summary>
    public string CurrentThemeKey => _theme.IsLocked ? ThemeCatalog.Dark.Key : _theme.CurrentKey;

    /// <summary>全部轮换图展示名，供「选择轮换图」菜单使用。</summary>
    public IReadOnlyList<string> PhotoNames => _photo.PhotoNames;

    /// <summary>当前轮换图目录序号；无图时为 -1。</summary>
    public int CurrentPhotoIndex => _photo.CurrentIndex;

    /// <summary>轮换图模式锁定深色，此时不允许切换主题。</summary>
    public bool CanChangeTheme => !PhotoOn;

    partial void OnPhotoOnChanged(bool value)
    {
        OnPropertyChanged(nameof(CanChangeTheme));
        // 背景图开启时窗口宽度锁定为满列宽，开关背景会改变窗口宽度。
        UpdateWidth();
    }

    /// <summary>是否定时切换图片；关闭后仍保留当前图片并支持手动切换。</summary>
    public bool PhotoAutoRotation => _config.PhotoAutoRotation;

    [ObservableProperty] private ThemePalette palette = ThemeCatalog.Dark;
    [ObservableProperty] private ImageSource? panelImage;
    [ObservableProperty] private bool photoOn;
    [ObservableProperty] private bool hasBattery;
    [ObservableProperty] private bool collapsed;
    [ObservableProperty] private bool autoStart;
    [ObservableProperty] private int refreshSeconds;
    [ObservableProperty] private int photoIntervalSeconds;
    // 监控项开关变化时自增，供设置面板刷新勾选状态。
    [ObservableProperty] private int metricFlagsRevision;
    [ObservableProperty] private double fit = 1;
    [ObservableProperty] private double baseWidth = 500;

    /// <summary>
    /// 主窗置顶状态，直接持久化，不写注册表。
    /// 关闭后灵动岛不再压在 Z 序顶部，全屏应用会自然盖住它。
    /// </summary>
    public bool IsTopmost
    {
        get => _isTopmost;
        set
        {
            if (!SetProperty(ref _isTopmost, value))
            {
                return;
            }

            _config.SetTopmost(value);
            _log.Info($"置顶灵动岛已{(value ? "开启" : "关闭")}");
        }
    }

    [RelayCommand]
    private void ToggleTopmost() => IsTopmost = !IsTopmost;

    /// <summary>
    /// 遇到无法恢复的错误时是否跳过询问、直接重启。默认关闭：
    /// 静默重启会吞掉"出了什么问题"的信号，只在用户主动勾选后才用。
    /// </summary>
    public bool SilentRestart
    {
        get => _silentRestart;
        set
        {
            if (!SetProperty(ref _silentRestart, value))
            {
                return;
            }

            _config.SetSilentRestart(value);
            _log.Info($"出错时静默重启已{(value ? "开启" : "关闭")}");
        }
    }

    /// <summary>监控项是否参与采集与显示。</summary>
    public bool IsMetricEnabled(MetricKind kind) => _enabledMetrics.Contains(kind);

    /// <summary>当前生效的灵动岛大小倍率，供设置面板下拉回显。</summary>
    public double IslandScale => _config.IslandScale;

    /// <summary>
    /// 灵动岛整体大小倍率（1 / 1.25 / 1.5）。写配置后由 OnConfigChanged 统一重算 Fit，
    /// 窗口尺寸、圆环、文字与背景图随同一条 LayoutTransform 等比缩放。
    /// </summary>
    [RelayCommand]
    private void SetIslandScale(double scale)
    {
        _config.SetIslandScale(scale);
        _log.Info($"灵动岛大小调整为 {scale:0.##}x");
    }

    /// <summary>列键到指标枚举的唯一映射：建列与规范化共用，避免两处各写一份 switch。</summary>
    private static readonly Dictionary<string, MetricKind> ColumnKindByKey = new(StringComparer.Ordinal)
    {
        ["cpu"] = MetricKind.Cpu,
        ["mem"] = MetricKind.Memory,
        ["gpu"] = MetricKind.Gpu,
        ["disk"] = MetricKind.Disk,
        ["bat"] = MetricKind.Battery,
        ["net"] = MetricKind.Network,
        ["vol"] = MetricKind.Volume,
        ["bri"] = MetricKind.Brightness,
        ["bt"] = MetricKind.Bluetooth,
        ["wifi"] = MetricKind.Wifi,
    };

    /// <summary>设置监控项开关；写入配置后由 OnConfigChanged 统一刷新采样与列。</summary>
    public void SetMetricEnabled(MetricKind kind, bool enabled)
    {
        // 至少保留一个实际可显示的监控列，避免出现空灵动岛。
        int visibleAfter = _enabledMetrics.Count(item => item != kind && IsVisibleMetric(item));
        if (!enabled && visibleAfter == 0)
        {
            _log.Info("至少保留一个监控列，已忽略关闭操作");
            MetricFlagsRevision++;
            return;
        }

        // 监控列上限 6 列：再开一个可显示的监控列会超限，直接忽略并说明。
        if (enabled && IsVisibleMetric(kind) && visibleAfter >= AppConstants.MaxColumns)
        {
            _log.Info($"监控列上限 {AppConstants.MaxColumns} 列，已忽略开启 {kind} 操作");
            MetricFlagsRevision++;
            return;
        }

        _config.SetMetricEnabled(kind, enabled);
        _log.Info($"监控项 {kind} 已{(enabled ? "开启" : "关闭")}");
    }

    /// <summary>该监控项在当前硬件上是否可用：不可用时隐藏列、设置开关置灰。</summary>
    public bool IsMetricSupported(MetricKind kind) => IsVisibleMetric(kind);

    /// <summary>
    /// 当前硬件上实际能显示的监控项：电池由 HasBattery 判定，亮度/蓝牙/Wi‑Fi 由采样服务的能力探测判定
    /// （无对应硬件即不可显示），其余指标恒可显示。
    /// </summary>
    private bool IsVisibleMetric(MetricKind kind)
        => kind == MetricKind.Battery ? HasBattery : _sampling.IsMetricAvailable(kind);

    /// <summary>
    /// 把配置里的启用集合收敛成"能真正占列"的集合：只有启用且硬件可见的项才占列，
    /// 按 AllColumns 顺序保留前 MaxColumns 个，超出的启用项写回配置关闭。
    /// 这样开关状态与列一一对应，不会出现"开关开着却没有对应列"。
    /// 暂时不可见的启用项既不占列也不关闭，硬件回来后原样恢复。
    /// </summary>
    private IReadOnlySet<MetricKind> NormalizeMetricSelection(IReadOnlySet<MetricKind> enabled, bool persist)
    {
        List<MetricKind> dropped = [];
        int visibleCount = 0;
        foreach ((string key, string _) in AppConstants.AllColumns)
        {
            if (!ColumnKindByKey.TryGetValue(key, out MetricKind kind)
                || !enabled.Contains(kind)
                || !IsVisibleMetric(kind))
            {
                continue;
            }

            visibleCount++;
            if (visibleCount > AppConstants.MaxColumns)
            {
                dropped.Add(kind);
            }
        }

        if (dropped.Count == 0)
        {
            return enabled;
        }

        if (persist && !_normalizingMetrics)
        {
            // 写回配置会同步触发 OnConfigChanged，用标志挡住递归写回。
            bool resume = !_normalizingMetrics;
            _normalizingMetrics = true;
            try
            {
                foreach (MetricKind kind in dropped)
                {
                    _config.SetMetricEnabled(kind, false);
                }
            }
            finally
            {
                _normalizingMetrics = resume;
            }

            _log.Info($"监控列上限 {AppConstants.MaxColumns} 列，已关闭超限的 {string.Join(" / ", dropped)}");
        }

        return enabled.Where(kind => !dropped.Contains(kind)).ToHashSet();
    }

    /// <summary>读取配置中的监控项并收敛到列上限，必要时补开一个可显示项。</summary>
    private IReadOnlySet<MetricKind> ReadUsableMetrics()
    {
        IReadOnlySet<MetricKind> enabled = NormalizeMetricSelection(_config.EnabledMetrics, persist: true);
        if (enabled.Any(IsVisibleMetric))
        {
            return enabled;
        }

        _config.SetMetricEnabled(MetricKind.Cpu, true);
        return NormalizeMetricSelection(_config.EnabledMetrics, persist: false);
    }

    /// <summary>当前显示占用率的 GPU 索引；-1 表示自动取全部卡中最大值（默认口径）。</summary>
    [ObservableProperty] private int selectedGpuIndex = -1;

    /// <summary>硬件适配器名称列表（完整目录），顺序与采样快照的 GpuUsages 索引一致。</summary>
    public IReadOnlyList<string> GpuNames => _deviceInfo.GpuNames;

    /// <summary>
    /// 可展示的 GPU 目录索引，供下拉/菜单使用。
    /// 只在同一名字的卡之间用采样结果去重：同名组里仅保留曾给出有效读数的那块，过滤降级的同名卡；
    /// 名字唯一的卡一律保留，因为"暂时没有引擎实例"不等于降级（空闲的正常卡也会这样）。
    /// 索引保持目录原值，SelectedGpuIndex 仍可直接用。
    /// </summary>
    public IReadOnlyList<int> UsableGpuIndices { get; private set; } = [];

    // 有效 GPU 集合定死标志：确定后不再逐拍重建集合，也不再分配通知（热插拔 GPU 极罕见）。
    private bool _usableGpuSetFinalized;

    public bool HasMultipleGpus => UsableGpuIndices.Count > 1;

    /// <summary>
    /// 按"同名分组 + 采样有效性"刷新可展示列表：
    /// - 名字唯一的卡始终保留，避免把空闲的正常卡误判为降级；
    /// - 同名组只留曾采到有效值的卡；整组都还没数据时先全留，等采样稳定再收敛。
    /// 集合一旦确定（采样已给出有效卡，或没有需要收敛的同名分组）就定死，不再每拍重建。
    /// </summary>
    private void RefreshUsableGpuIndices()
    {
        if (_usableGpuSetFinalized)
        {
            return;
        }

        IReadOnlyList<string> names = _deviceInfo.GpuNames;
        IReadOnlyList<int> active = _sampling.ActiveGpuIndices;
        IReadOnlyList<int> usable = GpuCatalog.GetUsableIndices(names, active);

        if (usable.Count != UsableGpuIndices.Count
            || !usable.Zip(UsableGpuIndices).All(pair => pair.First == pair.Second))
        {
            UsableGpuIndices = usable;
            OnPropertyChanged(nameof(UsableGpuIndices));
            OnPropertyChanged(nameof(HasMultipleGpus));
        }

        bool hasSameNameGroup = false;
        for (int i = 0; i < names.Count && !hasSameNameGroup; i++)
        {
            for (int j = i + 1; j < names.Count; j++)
            {
                if (string.Equals(names[i], names[j], StringComparison.OrdinalIgnoreCase))
                {
                    hasSameNameGroup = true;
                    break;
                }
            }
        }

        _usableGpuSetFinalized = active.Count > 0
            || names.Count == 0
            || !_enabledMetrics.Contains(MetricKind.Gpu)
            || !hasSameNameGroup;
    }

    /// <summary>
    /// 选中的卡被过滤掉（只可能是同名组里那块降级的卡）时回退到"全部取最大"并写回配置，
    /// 免得界面一直停在一块永远读不到数的卡上。名字唯一的卡不会进入这里的回退分支。
    /// </summary>
    private void EnsureGpuSelectionUsable()
    {
        if (SelectedGpuIndex >= 0 && !UsableGpuIndices.Contains(SelectedGpuIndex))
        {
            SelectedGpuIndex = -1;
            _config.SetSelectedGpuIndex(-1);
            _log.Info("所选 GPU 无有效采样数据，已回退为全部取最大");
        }
    }

    /// <summary>切换显示某块 GPU 的占用率；单卡机器不展示切换入口。</summary>
    [RelayCommand]
    private void SelectGpu(int index)
    {
        SelectedGpuIndex = index;
        _config.SetSelectedGpuIndex(index);
        _log.Info($"切换 GPU 显示：{(index < 0 ? "全部（取最大）" : $"GPU {index}")}");
        try
        {
            ApplyValues();
        }
        catch
        {
            // 缓存尚未就绪时等下一拍刷新即可。
        }
    }

    // ==== 命令 ====
    [RelayCommand]
    private void OpenSettings() => OpenSettingsRequested?.Invoke();

    /// <summary>把灵动岛窗口恢复到屏幕顶端中央。</summary>
    [RelayCommand]
    private void ResetPosition()
    {
        _log.Info("重置灵动岛位置");
        ResetPositionRequested?.Invoke();
    }

    [RelayCommand]
    private void SetTheme(string key)
    {
        if (PhotoOn)
        {
            return;
        }

        _theme.SetTheme(key);
        _log.Info($"切换主题：{key}");
    }

    [RelayCommand]
    private void SetRefreshRate(int seconds)
    {
        if (seconds is not (1 or 2 or 5))
        {
            return;
        }

        RefreshSeconds = seconds;
        ApplySamplingInterval(seconds);
        _config.SetRefreshInterval(seconds);
        _log.Info($"刷新频率调整为 {seconds} 秒");
    }

    [RelayCommand]
    private void ToggleAutoStart()
    {
        bool enable = !AutoStart;
        _autoStart.SetEnabled(enable);
        AutoStart = _autoStart.IsEnabled;
        _log.Info($"开机自启动已{(enable ? "开启" : "关闭")}");
    }

    [RelayCommand]
    private void TogglePhotoMode(bool enable)
    {
        if (enable && !_photo.HasPhotos)
        {
            // 选图是异步交互（async void）：这里只发起上传请求，不再根据此刻的 HasPhotos 回写 PhotoOn，
            // 上传成功后会由 App 侧再次调用本命令真正开启，避免状态来回取反。
            UploadRequested?.Invoke();
            return;
        }

        if (enable)
        {
            _photo.SetEnabled(true);
            _theme.LockDark();
        }
        else
        {
            _photo.SetEnabled(false);
            _theme.RestoreUserTheme();
        }

        PhotoOn = _photo.Enabled;
        _log.Info($"图片背景已{(PhotoOn ? "开启" : "关闭")}");
    }

    [RelayCommand]
    private void SetPhotoAutoRotation(bool enabled)
    {
        if (_config.PhotoAutoRotation == enabled)
        {
            return;
        }

        _config.SetPhotoAutoRotation(enabled);
        // 「禁用自动轮换」复用图片轮换冻结机制，不再另写一套定时器启停逻辑。
        if (enabled)
        {
            // 窗口仍处于托盘隐藏状态时启用自动轮换，先补上隐藏冻结，避免不可见时开始轮换。
            if (Collapsed)
            {
                _photo.Freeze(PhotoFreezeReason.Hidden);
            }

            _photo.Resume(PhotoFreezeReason.AutoRotation);
        }
        else
        {
            _photo.Freeze(PhotoFreezeReason.AutoRotation);
        }

        OnPropertyChanged(nameof(PhotoAutoRotation));
        _log.Info($"自动轮换已{(enabled ? "开启" : "禁用")}");
    }

    /// <summary>是否随机切换下一张轮换图；关闭时按目录顺序推进。</summary>
    public bool PhotoRandom
    {
        get => _config.PhotoRandom;
        set
        {
            if (_config.PhotoRandom == value)
            {
                return;
            }

            _config.SetPhotoRandom(value);
            OnPropertyChanged();
            _log.Info($"随机轮换已{(value ? "开启" : "关闭")}");
        }
    }

    [RelayCommand]
    private void SetPhotoRandom(bool enabled) => PhotoRandom = enabled;

    [RelayCommand]
    private void SetPhotoInterval(int seconds)
    {
        _photo.SetInterval(seconds);
        _log.Info($"轮换间隔调整为 {seconds} 秒");
    }

    [RelayCommand]
    private void NextPhoto() => _photo.Next();

    [RelayCommand]
    private void SelectPhoto(int index) => _photo.Select(index);

    /// <summary>
    /// 轮换图文件夹内容变化的通知入口：服务已完成同步，这里刷新菜单数据并记日志。
    /// 「选择轮换图」子菜单在打开时按这些最新数据重建。
    /// </summary>
    private void OnPhotoFilesChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(PhotoNames));
        OnPropertyChanged(nameof(CurrentPhotoIndex));
        _log.Info($"轮换图文件夹内容变化，已同步 {_photo.Count} 张图片");
    }

    [RelayCommand]
    private void UploadPhotos() => UploadRequested?.Invoke();

    [RelayCommand]
    private void OpenReport() => _error.Show();

#if DEBUG // DEBUG 发布专用：手动抛出异常
    [RelayCommand]
    private void ThrowNewException() => throw new Exception("这是一个测试异常，用来测试异常堆栈信息是否能正常生成。");

    /// <summary>
    /// 模拟"无法安全恢复"的异常，用来验证致命异常的处理流程。
    /// 抛的是托管侧新建的实例，不会真的申请内存，因此触发不会拖垮系统。
    /// 需要二次确认，避免误点直接把程序重启或退出。
    /// </summary>
    [RelayCommand]
    private void ThrowFatalException()
    {
        MessageBoxResult confirm = MessageBox.Show(
            "将抛出一个 OutOfMemoryException（不会真的耗尽内存）。\n\n程序会冻结监控模块、定格当前读数，然后询问是否重启（若已开启“出错时静默重启”则直接重启）。\n\n确定要触发吗？",
            "调试：触发不可恢复异常",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning,
            MessageBoxResult.Cancel);

        if (confirm != MessageBoxResult.OK)
        {
            return;
        }

        _log.Info("调试：手动触发不可恢复异常");
        throw new OutOfMemoryException("调试：模拟不可恢复异常，用于验证致命异常不被吞掉");
    }

    /// <summary>调试用：模拟"窗口隐藏"触发的冻结，验证界面定格与恢复。</summary>
    [RelayCommand]
    private void FreezeSamplingDebug() => FreezeSampling("调试菜单手动触发");

    /// <summary>调试用：解冻，验证恢复后不会出现跨越冻结时长的尖峰。</summary>
    [RelayCommand]
    private void ResumeSamplingDebug() => ResumeSampling("调试菜单手动触发");
#endif

    [RelayCommand]
    private void CollapseToTray()
    {
        Collapsed = true;
        HideRequested?.Invoke();
        // 窗口看不见时没人看数值，继续采样只是白烧 CPU；冻结比 Stop/Start 便宜，且读数会定格。
        FreezeSampling("灵动岛收起为托盘图标");
        // 窗口隐藏时同步冻结图片轮换：停止定时推进与后台解码，避免不可见时继续解 1200px PNG。
        // 已禁用自动轮换时图片轮换本就处于冻结状态，不重复叠加隐藏冻结。
        if (PhotoAutoRotation)
        {
            _photo.Freeze(PhotoFreezeReason.Hidden);
        }

        _tray.Show();
        _log.Info("灵动岛已收起为托盘图标");
    }

    [RelayCommand]
    private void RestoreFromTray()
    {
        Collapsed = false;
        _tray.Hide();
        ResumeSampling("灵动岛从托盘恢复");
        _photo.Resume(PhotoFreezeReason.Hidden);
        _log.Info("灵动岛已从托盘恢复");
        ShowRequested?.Invoke();
    }

    /// <summary>
    /// 冻结采样。已释放时静默跳过：致命异常路径会先析构采样服务，
    /// 之后再走到托盘相关命令属于正常收尾，不该因此再抛异常。
    /// </summary>
    private void FreezeSampling(string reason)
    {
        try
        {
            _sampling.Freeze();
            _log.Info($"采样已冻结（{reason}）");
        }
        catch (ObjectDisposedException)
        {
            _log.Info($"采样服务已释放，跳过冻结（{reason}）");
        }
    }

    private void ResumeSampling(string reason)
    {
        try
        {
            _sampling.Resume();
            _log.Info($"采样已恢复（{reason}）");
        }
        catch (ObjectDisposedException)
        {
            _log.Info($"采样服务已释放，跳过恢复（{reason}）");
        }
    }

    [RelayCommand]
    private void Exit()
    {
        _log.Info("用户请求退出灵动岛");
        ExitRequested?.Invoke();
    }

    // ==== 内部实现 ====
    private void OnSampleUpdated(object? sender, SampleUpdatedEventArgs args)
    {
        lock (_sampleGate)
        {
            if (_applyScheduled)
            {
                return;
            }

            _applyScheduled = true;
        }

        // 事件只作为刷新信号；数值从采样服务的单指标入口读取。
        _ = _ui.InvokeAsync(() =>
        {
            try
            {
                ApplyValues();
            }
            catch (Exception ex)
            {
                // 刷新失败不能把 _applyScheduled 留在 true，否则后续所有采样都被吞掉、界面永久停更。
                _log.Error("刷新监控数值失败", ex);
            }
            finally
            {
                lock (_sampleGate)
                {
                    _applyScheduled = false;
                }
            }
        });
    }

    private void BuildColumns()
    {
        Columns.Clear();
        // 所有监控列等宽，宽度已含列间距。
        foreach ((string key, string label) in AppConstants.AllColumns)
        {
            // 列数上限 6 列，超出部分不再追加（开启前的 SetMetricEnabled 已拦截，这里兜底）。
            if (Columns.Count >= AppConstants.MaxColumns)
            {
                break;
            }

            // 未知键直接跳过：绝不兜底成某个已有指标，否则会重复显示同一列。
            if (!ColumnKindByKey.TryGetValue(key, out MetricKind kind))
            {
                continue;
            }

            if (_enabledMetrics.Contains(kind) && IsVisibleMetric(kind))
            {
                Columns.Add(new MetricColumnViewModel(kind, label, AppConstants.ColumnSpan));
            }
        }
    }

    /// <summary>按列读取各自的最新值，不再从合并快照统一取数。</summary>
    private void ApplyValues()
    {
        // 采样侧可能新识别出有效 GPU：刷新展示列表并纠正停在降级卡上的选择。
        RefreshUsableGpuIndices();
        EnsureGpuSelectionUsable();

        // 电池热插拔：硬件能力变化时重建列并重算宽度。
        bool hasBattery = _sampling.GetBattery().Percent.HasValue;
        if (hasBattery != HasBattery)
        {
            HasBattery = hasBattery;
            // 电池出现/消失会改变“哪些启用项真正占列”，超限项要重新收敛。
            SyncMetricSelection();
            BuildColumns();
            ApplyTheme();
            UpdateScale();
            ResetSamplingClock();
            _log.Info($"电池硬件状态变化，监控列 {Columns.Count} 个，已重启采样时钟");
        }

        // 一次刷新共用一块栈缓冲：格式化不再为每一列、每一拍分配字符串。
        Span<char> text = stackalloc char[32];
        foreach (MetricColumnViewModel column in Columns)
        {
            switch (column.Kind)
            {
                case MetricKind.Cpu:
                    double cpu = _sampling.GetCpuUsage();
                    column.Update(cpu, Formatting.Percent(cpu, text));
                    break;
                case MetricKind.Memory:
                    double memory = _sampling.GetMemoryUsage();
                    column.Update(memory, Formatting.Percent(memory, text));
                    break;
                case MetricKind.Gpu:
                    IReadOnlyList<double?> usages = _sampling.GetGpuUsages();
                    double? gpuUsage = SelectedGpuIndex is >= 0 && SelectedGpuIndex < usages.Count
                        ? usages[SelectedGpuIndex]
                        : _sampling.GetMaxGpuUsage();
                    column.Update(gpuUsage ?? 0,
                        gpuUsage is null ? "—" : Formatting.Percent(gpuUsage.Value, text));
                    break;
                case MetricKind.Disk:
                    double disk = _sampling.GetDiskUsage();
                    column.Update(disk, Formatting.Percent(disk, text));
                    break;
                case MetricKind.Battery:
                    (float? battery, bool charging) = _sampling.GetBattery();
                    column.Update((battery ?? 0) / 100.0, Formatting.Battery(battery, charging, text));
                    break;
                case MetricKind.Network:
                    (double down, double up) = _sampling.GetNetworkRate();
                    // 圆环取两个方向中较大者，避免只看合计时低估占用。
                    column.Update(
                        Math.Max(down, up) / AppConstants.NetworkFullScale,
                        Formatting.Network(down, up, text));
                    break;
                case MetricKind.Volume:
                    double? volume = _sampling.GetVolume();
                    if (volume is null)
                    {
                        // 读不到（无输出端点 / COM 调用失败）：退化成占位符，不显示假的 0%。
                        column.Update(0, "—");
                    }
                    else if (_sampling.GetMuted() == true)
                    {
                        // 静音时端点仍报告静音前的刻度，占用必须按 0 渲染，否则圆环会显示"有声音"。
                        column.Update(0, "静音");
                    }
                    else
                    {
                        column.Update(volume.Value, Formatting.Percent(volume.Value, text));
                    }
                    break;
                case MetricKind.Brightness:
                    double? brightness = _sampling.GetBrightness();
                    column.Update(brightness ?? 0,
                        brightness is null ? "—" : Formatting.Percent(brightness.Value, text));
                    break;
                case MetricKind.Bluetooth:
                    bool? bluetoothOn = _sampling.GetBluetoothOn();
                    // 开/关状态用伪占用渲染：开 = 100% 圆环，关 = 0% 圆环。
                    column.Update(bluetoothOn == true ? 1 : 0,
                        bluetoothOn is null ? "—" : (bluetoothOn.Value ? "开" : "关"));
                    break;
                case MetricKind.Wifi:
                    bool? wifiOn = _sampling.GetWifiOn();
                    column.Update(wifiOn == true ? 1 : 0,
                        wifiOn is null ? "—" : (wifiOn.Value ? "开" : "关"));
                    break;
            }
        }
    }

    private void ApplyTheme()
    {
        Palette = _theme.Palette;
        foreach (MetricColumnViewModel column in Columns)
        {
            column.ApplyPalette(Palette);
        }
    }

    private void ApplyPhoto()
    {
        PhotoOn = _photo.Enabled;
        PanelImage = PhotoOn ? _photo.CurrentImage : null;

        if (PhotoOn)
        {
            // 目录清空后又放回图片时服务会自动恢复轮换，界面这里补上深色锁定，与手动开启保持同一状态。
            if (!_theme.IsLocked)
            {
                _theme.LockDark();
            }
            return;
        }

        // 图片被删空、读取失败或用户取消上传时轮换会自己关掉；此时必须解除深色锁定，
        // 否则界面会一直停在锁定主题、主题菜单也永久不可用。
        if (_theme.IsLocked)
        {
            _theme.RestoreUserTheme();
            _log.Info("轮换图不可用，已恢复用户主题");
        }
    }

    private void OnMonitorFaulted(object? sender, MonitorFaultedEventArgs args)
    {
        _error.Record(args.Source, args.Exception);
        _log.Error($"监控采集异常（{args.Source}）", args.Exception);
    }

    /// <summary>
    /// 硬件能力变化（插拔无线网卡、音频端点出现等）：重建监控列并刷新设置面板的置灰状态。
    /// 事件来自后台采样线程，必须切回界面线程。
    /// </summary>
    /// <summary>
    /// 收敛启用集合并同步到采样服务：硬件能力变化后可能有新的启用项开始占列（要进采样集），
    /// 也可能因多出一列而超限（要按上限写回关闭）。返回是否真的改动了生效集合。
    /// </summary>
    private bool SyncMetricSelection()
    {
        IReadOnlySet<MetricKind> enabled = ReadUsableMetrics();
        bool changed = enabled.Count != _enabledMetrics.Count
            || _enabledMetrics.Any(kind => !enabled.Contains(kind));
        if (!changed)
        {
            return false;
        }

        _enabledMetrics = enabled;
        // GPU 监控项重新启用时允许重新判定一次可用卡集合（启用后随即重新定死）。
        _usableGpuSetFinalized = false;
        ApplySamplingMetrics(enabled);
        return true;
    }

    private void OnAvailabilityChanged(object? sender, EventArgs e)
    {
        _ui.InvokeAsync(() =>
        {
            int before = Columns.Count;
            // 能力变化会改变“哪些启用项能真正占列”，先重新收敛一次：多出来的可见项要进采样集
            // （否则列出现但读数一直是“—”），超限的启用项要写回关闭。
            SyncMetricSelection();
            MetricFlagsRevision++;
            BuildColumns();
            ApplyTheme();
            UpdateScale();
            ApplyValues();
            if (Columns.Count != before)
            {
                _log.Info($"硬件能力变化，监控列 {before} → {Columns.Count} 个");
            }
        });
    }

    private void OnThemeChanged(object? sender, EventArgs e) => ApplyTheme();

    private void OnPhotoChanged(object? sender, EventArgs e) => ApplyPhoto();

    private void OnConfigChanged(object? sender, EventArgs e)
    {
        PhotoIntervalSeconds = _config.PhotoInterval;
        OnPropertyChanged(nameof(PhotoAutoRotation));
        OnPropertyChanged(nameof(PhotoRandom));

        if (RefreshSeconds != _config.RefreshInterval)
        {
            RefreshSeconds = _config.RefreshInterval;
            ApplySamplingInterval(RefreshSeconds);
        }

        if (_isTopmost != _config.Topmost)
        {
            IsTopmost = _config.Topmost;
        }

        if (_silentRestart != _config.SilentRestart)
        {
            SilentRestart = _config.SilentRestart;
        }

        // 灵动岛大小改变：只重算 Fit，窗口尺寸、圆环、文字与背景图一起等比缩放，列集合不动。
        double configuredScale = _config.IslandScale;
        if (Math.Abs(configuredScale - _islandScale) > 1e-9)
        {
            _islandScale = configuredScale;
            OnPropertyChanged(nameof(IslandScale));
            UpdateScale();
        }

        int configuredGpu = _config.SelectedGpuIndex;
        if (SelectedGpuIndex != configuredGpu
            && configuredGpu < _deviceInfo.GpuNames.Count)
        {
            SelectedGpuIndex = configuredGpu;
            ApplyValues();
        }

        // 配置变化后统一收敛一次（含列上限），生效集合真变了才重建列。
        // SetEnabledMetrics 会在列集合变化时重启采样时钟，让各列从同一拍开始。
        if (SyncMetricSelection())
        {
            BuildColumns();
            ApplyTheme();
            UpdateScale();
            ApplyValues();
            MetricFlagsRevision++;
            _log.Info($"监控列调整为 {Columns.Count} 个，采样时钟已重启");
        }
    }

    /// <summary>
    /// 采样服务在致命异常路径会先被析构，此后退出收尾期间仍可能有配置变更（如保存设置）触发这些调用；
    /// 统一吞掉 ObjectDisposedException，避免把已释放状态放大成 UI 线程未处理异常。
    /// </summary>
    private void ApplySamplingInterval(int seconds)
    {
        try
        {
            _sampling.Interval = TimeSpan.FromSeconds(seconds);
        }
        catch (ObjectDisposedException)
        {
            _log.Info("采样服务已释放，跳过刷新频率更新");
        }
    }

    private void ApplySamplingMetrics(IReadOnlySet<MetricKind> enabled)
    {
        try
        {
            _sampling.SetEnabledMetrics(enabled);
        }
        catch (ObjectDisposedException)
        {
            _log.Info("采样服务已释放，跳过监控项更新");
        }
    }

    private void ResetSamplingClock()
    {
        try
        {
            _sampling.ResetClock();
        }
        catch (ObjectDisposedException)
        {
            _log.Info("采样服务已释放，跳过采样时钟重置");
        }
    }

    private void UpdateScale()
    {
        // 缩放基准固定按满列 6 列计算（不再区分有无电池）：轮换图裁剪与整体比例不随列数变化。
        // 用户倍率在基准之上相乘，1x 时与旧行为完全一致。
        double referenceWidth = AppConstants.FullStripWidth;
        _scale.Refresh(referenceWidth, _config.IslandScale);
        Fit = _scale.Fit;

        UpdateWidth();
    }

    /// <summary>
    /// 按当前状态计算灵动岛宽度：平时随可见列数增减；显示图片背景时锁定为满列宽，
    /// 与唯一的那一个裁剪尺寸（PhotoPanelWidth × PhotoPanelHeight）保持等比，避免贴图被二次裁切。
    /// </summary>
    private void UpdateWidth()
    {
        // 各列宽度并不相同，按可见列的实际宽度合计（含列间距）算窗口宽度。
        double contentWidth = AppConstants.StripWidth(Columns.Sum(column => column.Width));
        double width = PhotoOn ? Math.Max(contentWidth, AppConstants.FullStripWidth) : contentWidth;
        if (Math.Abs(BaseWidth - width) > 0.5)
        {
            BaseWidth = width;
            _log.Info($"监控列 {Columns.Count} 个，灵动岛宽度调整为 {width:0.#}");
        }
    }

    /// <summary>显示设置变化（分辨率调整、主屏切换）后重新计算缩放比例与窗口宽度。</summary>
    public void RefreshScreenMetrics() => UpdateScale();

    public void Dispose()
    {
        _sampling.SampleUpdated -= OnSampleUpdated;
        _sampling.MonitorFaulted -= OnMonitorFaulted;
        _sampling.AvailabilityChanged -= OnAvailabilityChanged;
        _theme.ThemeChanged -= OnThemeChanged;
        _photo.Changed -= OnPhotoChanged;
        _photo.FilesChanged -= OnPhotoFilesChanged;
        _config.Changed -= OnConfigChanged;
    }
}

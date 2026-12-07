using System.Collections.ObjectModel;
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
    private readonly IFullscreenDetector _fullscreen;
    private readonly IAutoStartService _autoStart;
    private readonly IErrorReportService _error;
    private readonly ILogService _log;
    private readonly ITrayService _tray;
    private readonly IDeviceInfoService _deviceInfo;
    private bool _isTopmost;
    private IReadOnlySet<MetricKind> _enabledMetrics;
    // 后台采样频率快于 UI 消费能力时合并为一次 UI 刷新，避免 InvokeAsync 排队堆积。
    private readonly object _sampleGate = new();
    private bool _applyScheduled;

    public IslandViewModel(
        ISamplingService sampling,
        IConfigService config,
        IThemeService theme,
        IPhotoService photo,
        IScaleService scale,
        IFullscreenDetector fullscreen,
        IAutoStartService autoStart,
        IErrorReportService error,
        ILogService log,
        ITrayService tray,
        IDeviceInfoService deviceInfo)
    {
        _ui = System.Windows.Application.Current.Dispatcher;
        _sampling = sampling;
        _config = config;
        _theme = theme;
        _photo = photo;
        _scale = scale;
        _fullscreen = fullscreen;
        _autoStart = autoStart;
        _error = error;
        _log = log;
        _tray = tray;
        _deviceInfo = deviceInfo;
        _isTopmost = config.Topmost;
        HasBattery = _sampling.GetBattery().Percent.HasValue;
        _enabledMetrics = ReadUsableMetrics();
        _sampling.SetEnabledMetrics(_enabledMetrics);

        _sampling.SampleUpdated += OnSampleUpdated;
        _sampling.MonitorFaulted += (_, args) =>
        {
            _error.Record(args.Source, args.Exception);
            _log.Error($"监控采集异常（{args.Source}）", args.Exception);
        };
        _theme.ThemeChanged += (_, _) => ApplyTheme();
        _photo.Changed += (_, _) => ApplyPhoto();
        _fullscreen.StateChanged += (_, active) =>
            _ui.InvokeAsync(() => HiddenForFullscreen = active);
        _config.Changed += (_, _) => OnConfigChanged();

        BuildColumns();
        ApplyTheme();

        _photo.Scan();
        bool shouldRotate = _config.Photos && _photo.HasPhotos;
        if (shouldRotate)
        {
            _theme.LockDark();
            _photo.SetEnabled(true);
        }
        else if (_config.Photos && !_photo.HasPhotos)
        {
            _photo.SetEnabled(false);
        }

        ApplyPhoto();
        RefreshSeconds = _config.RefreshInterval;
        _sampling.Interval = TimeSpan.FromSeconds(RefreshSeconds);
        PhotoIntervalSeconds = _config.PhotoInterval;
        // 旧配置可能存在非置顶却开启全屏隐藏，启动时自动纠正。
        FullscreenHide = _config.FullscreenHide && IsTopmost;
        if (_config.FullscreenHide && !IsTopmost)
        {
            _config.SetFullscreenHide(false);
        }

        _fullscreen.IsEnabled = FullscreenHide;
        AutoStart = _autoStart.IsEnabled;

        UpdateScale();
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

    /// <summary>轮换图模式锁定深色，此时不允许切换主题。</summary>
    public bool CanChangeTheme => !PhotoOn;

    partial void OnPhotoOnChanged(bool value) => OnPropertyChanged(nameof(CanChangeTheme));

    [ObservableProperty] private ThemePalette palette = ThemeCatalog.Dark;
    [ObservableProperty] private ImageSource? panelImage;
    [ObservableProperty] private bool photoOn;
    [ObservableProperty] private bool hasBattery;
    [ObservableProperty] private bool hiddenForFullscreen;
    [ObservableProperty] private bool collapsed;
    [ObservableProperty] private bool autoStart;
    [ObservableProperty] private bool fullscreenHide;
    [ObservableProperty] private int refreshSeconds;
    [ObservableProperty] private int photoIntervalSeconds;
    // 监控项开关变化时自增，供设置面板刷新勾选状态。
    [ObservableProperty] private int metricFlagsRevision;
    [ObservableProperty] private double fit = 1;
    [ObservableProperty] private double baseWidth = 500;
    [ObservableProperty] private double baseHeight = 54;

    /// <summary>主窗置顶状态，直接持久化，不写注册表。</summary>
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
            OnPropertyChanged(nameof(CanFullscreenHide));
            OnPropertyChanged(nameof(EffectiveTopmost));
            if (value)
            {
                return;
            }

            // 非置顶时灵动岛本就会被其他窗口遮挡，全屏自动隐藏失去意义。
            if (FullscreenHide)
            {
                FullscreenHide = false;
            }

            if (_config.FullscreenHide)
            {
                _config.SetFullscreenHide(false);
            }

            _fullscreen.IsEnabled = false;
            HiddenForFullscreen = false;
            ShowRequested?.Invoke();
        }
    }

    /// <summary>只有置顶状态下才允许按全屏自动隐藏。</summary>
    public bool CanFullscreenHide => IsTopmost;

    /// <summary>实际生效的置顶状态：全屏隐藏期间临时取消，用户配置保持不变。</summary>
    public bool EffectiveTopmost => IsTopmost && !HiddenForFullscreen;

    partial void OnHiddenForFullscreenChanged(bool value)
    {
        OnPropertyChanged(nameof(EffectiveTopmost));
        _log.Info($"全屏状态变化：{(value ? "临时取消置顶并置底" : "恢复原置顶状态")}");
    }

    /// <summary>监控项是否参与采集与显示。</summary>
    public bool IsMetricEnabled(MetricKind kind) => _enabledMetrics.Contains(kind);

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

        _config.SetMetricEnabled(kind, enabled);
        _log.Info($"监控项 {kind} 已{(enabled ? "开启" : "关闭")}");
    }

    /// <summary>无电池机器上电池列不参与显示，也不计入“至少一列”的判断。</summary>
    private bool IsVisibleMetric(MetricKind kind) => HasBattery || kind != MetricKind.Battery;

    /// <summary>读取配置中的监控项，必要时补开一个可显示项。</summary>
    private IReadOnlySet<MetricKind> ReadUsableMetrics()
    {
        IReadOnlySet<MetricKind> enabled = _config.EnabledMetrics;
        if (enabled.Any(IsVisibleMetric))
        {
            return enabled;
        }

        _config.SetMetricEnabled(MetricKind.Cpu, true);
        return _config.EnabledMetrics;
    }

    /// <summary>当前显示占用率的 GPU 索引；-1 表示自动取全部卡中最大值（默认口径）。</summary>
    [ObservableProperty] private int selectedGpuIndex = -1;

    /// <summary>硬件适配器名称列表，顺序与采样快照的 GpuUsages 索引一致。</summary>
    public IReadOnlyList<string> GpuNames => _deviceInfo.GpuNames;

    public bool HasMultipleGpus => _deviceInfo.GpuNames.Count > 1;

    /// <summary>切换显示某块 GPU 的占用率；单卡机器不展示切换入口。</summary>
    [RelayCommand]
    private void SelectGpu(int index)
    {
        SelectedGpuIndex = index;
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
        _sampling.Interval = TimeSpan.FromSeconds(seconds);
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
    private void ToggleFullscreenHide()
    {
        if (!CanFullscreenHide)
        {
            return;
        }

        FullscreenHide = !FullscreenHide;
        _fullscreen.IsEnabled = FullscreenHide;
        _config.SetFullscreenHide(FullscreenHide);
        _log.Info($"全屏自动隐藏已{(FullscreenHide ? "开启" : "关闭")}");
        if (!FullscreenHide)
        {
            HiddenForFullscreen = false;
            ShowRequested?.Invoke();
        }
    }

    [RelayCommand]
    private void TogglePhotoMode(bool enable)
    {
        if (enable && !_photo.HasPhotos)
        {
            UploadRequested?.Invoke();
            if (!_photo.HasPhotos)
            {
                PhotoOn = false;
                return;
            }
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
        _log.Info($"图片轮换已{(PhotoOn ? "开启" : "关闭")}");
    }

    [RelayCommand]
    private void SetPhotoInterval(int seconds)
    {
        _photo.SetInterval(seconds);
        _log.Info($"轮换间隔调整为 {seconds} 秒");
    }

    [RelayCommand]
    private void NextPhoto() => _photo.Next();

    [RelayCommand]
    private void UploadPhotos() => UploadRequested?.Invoke();

    [RelayCommand]
    private void OpenReport() => _error.Show();

#if DEBUG // DEBUG 发布专用：手动抛出异常
    [RelayCommand]
    private void ThrowNewException() => throw new Exception("这是一个测试异常，用来测试异常堆栈信息是否能正常生成。");
#endif

    [RelayCommand]
    private void CollapseToTray()
    {
        Collapsed = true;
        HideRequested?.Invoke();
        _tray.Show();
        _log.Info("灵动岛已收起为托盘图标");
    }

    [RelayCommand]
    private void RestoreFromTray()
    {
        Collapsed = false;
        _tray.Hide();
        _log.Info("灵动岛已从托盘恢复");
        if (_fullscreen.IsFullscreen)
        {
            // 仍处于全屏时保持隐藏，避免胶囊弹回全屏上层；退出全屏后由检测器恢复。
            HiddenForFullscreen = true;
            return;
        }

        HiddenForFullscreen = false;
        ShowRequested?.Invoke();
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
            lock (_sampleGate)
            {
                _applyScheduled = false;
            }

            ApplyValues();
        });
    }

    private void BuildColumns()
    {
        Columns.Clear();
        // 等宽列 + 计入列宽的间距，保证相邻指标间隔一致。
        double uniformWidth = AppConstants.ColumnWidth(HasBattery);
        IEnumerable<(string Key, string Label, double Width)> columns = AppConstants.AllColumns
            .Where(column => HasBattery || column.Key != "bat");
        foreach ((string key, string label, _) in columns)
        {
            MetricKind kind = key switch
            {
                "cpu" => MetricKind.Cpu,
                "mem" => MetricKind.Memory,
                "gpu" => MetricKind.Gpu,
                "disk" => MetricKind.Disk,
                "bat" => MetricKind.Battery,
                _ => MetricKind.Network,
            };
            if (_enabledMetrics.Contains(kind))
            {
                Columns.Add(new MetricColumnViewModel(kind, label, uniformWidth));
            }
        }
    }

    /// <summary>按列读取各自的最新值，不再从合并快照统一取数。</summary>
    private void ApplyValues()
    {
        // 电池热插拔：硬件能力变化时重建列并重算宽度。
        bool hasBattery = _sampling.GetBattery().Percent.HasValue;
        if (hasBattery != HasBattery)
        {
            HasBattery = hasBattery;
            BuildColumns();
            ApplyTheme();
            UpdateScale();
            _sampling.ResetClock();
            _log.Info($"电池硬件状态变化，监控列 {Columns.Count} 个，已重启采样时钟");
        }

        foreach (MetricColumnViewModel column in Columns)
        {
            switch (column.Kind)
            {
                case MetricKind.Cpu:
                    double cpu = _sampling.GetCpuUsage();
                    column.Update(cpu, Formatting.Percent(cpu));
                    break;
                case MetricKind.Memory:
                    double memory = _sampling.GetMemoryUsage();
                    column.Update(memory, Formatting.Percent(memory));
                    break;
                case MetricKind.Gpu:
                    IReadOnlyList<double?> usages = _sampling.GetGpuUsages();
                    double? gpuUsage = SelectedGpuIndex is >= 0 && SelectedGpuIndex < usages.Count
                        ? usages[SelectedGpuIndex]
                        : _sampling.GetMaxGpuUsage();
                    column.Update(gpuUsage ?? 0,
                        gpuUsage is null ? "—" : Formatting.Percent(gpuUsage.Value));
                    break;
                case MetricKind.Disk:
                    double disk = _sampling.GetDiskUsage();
                    column.Update(disk, Formatting.Percent(disk));
                    break;
                case MetricKind.Battery:
                    (float? battery, bool charging) = _sampling.GetBattery();
                    column.Update((battery ?? 0) / 100.0,
                        battery is null ? "—"
                            : $"{(charging ? "⚡" : string.Empty)}{battery:0}%");
                    break;
                case MetricKind.Network:
                    (double down, double up) = _sampling.GetNetworkRate();
                    // 圆环取两个方向中较大者，避免只看合计时低估占用。
                    column.Update(
                        Math.Max(down, up) / AppConstants.NetworkFullScale,
                        $"↓{Formatting.Speed(down)} ↑{Formatting.Speed(up)}");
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
    }

    private void OnConfigChanged()
    {
        PhotoIntervalSeconds = _config.PhotoInterval;

        if (RefreshSeconds != _config.RefreshInterval)
        {
            RefreshSeconds = _config.RefreshInterval;
            _sampling.Interval = TimeSpan.FromSeconds(RefreshSeconds);
        }

        bool configFullscreenHide = _config.FullscreenHide && IsTopmost;
        if (configFullscreenHide != FullscreenHide)
        {
            FullscreenHide = configFullscreenHide;
            _fullscreen.IsEnabled = FullscreenHide;
            if (!FullscreenHide)
            {
                HiddenForFullscreen = false;
                ShowRequested?.Invoke();
            }
        }

        if (!IsTopmost && _config.FullscreenHide)
        {
            _config.SetFullscreenHide(false);
        }

        if (_isTopmost != _config.Topmost)
        {
            IsTopmost = _config.Topmost;
        }

        IReadOnlySet<MetricKind> enabled = ReadUsableMetrics();
        bool changed = enabled.Count != _enabledMetrics.Count
            || _enabledMetrics.Any(kind => !enabled.Contains(kind));
        if (changed)
        {
            _enabledMetrics = enabled;
            // SetEnabledMetrics 会在列集合变化时重启采样时钟，让各列从同一拍开始。
            _sampling.SetEnabledMetrics(enabled);
            BuildColumns();
            ApplyTheme();
            UpdateScale();
            ApplyValues();
            MetricFlagsRevision++;
            _log.Info($"监控列调整为 {Columns.Count} 个，采样时钟已重启");
        }
    }

    private void UpdateScale()
    {
        // 缩放基准固定按满列计算：轮换图裁剪与整体比例不随列数变化。
        double referenceWidth = AppConstants.StripWidth(HasBattery);
        _scale.Refresh(referenceWidth);
        Fit = _scale.Fit;

        // 实际窗口宽度随当前显示的列数增减。
        double width = AppConstants.StripWidth(Columns.Count, HasBattery);
        if (Math.Abs(BaseWidth - width) > 0.5)
        {
            BaseWidth = width;
            _log.Info($"监控列 {Columns.Count} 个，灵动岛宽度调整为 {width:0.#}");
        }

        BaseHeight = AppConstants.StripHeight + AppConstants.MorphGrow + AppConstants.MorphWindowPad;
    }

    public void Dispose()
    {
        _sampling.SampleUpdated -= OnSampleUpdated;
    }
}

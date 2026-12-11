using System.ComponentModel;
using System.Diagnostics;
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
        };

    private readonly IslandViewModel _island;
    private readonly PropertyChangedEventHandler _onIslandPropertyChanged;

    public SettingsViewModel(IslandViewModel island)
    {
        _island = island;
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
                enabled => _island.SetMetricEnabled(pair.Key, enabled)))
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
            case nameof(IslandViewModel.PhotoIntervalSeconds):
                OnPropertyChanged(nameof(PhotoIntervalText));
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
                foreach (MetricToggleViewModel option in MetricOptions)
                {
                    option.Refresh();
                }
                break;
            case nameof(IslandViewModel.SelectedGpuIndex):
                OnPropertyChanged(nameof(SelectedGpuComboIndex));
                break;
        }
    }

    public event Action? CloseRequested;

    public IReadOnlyList<ThemeOption> Themes => _island.ThemeItems();
    public int[] RefreshRates => [1, 2, 5];
    public IReadOnlyList<MetricToggleViewModel> MetricOptions { get; }

    /// <summary>
    /// GPU 显示下拉项：首项为"全部（取最大）"，其后按索引对应各物理 GPU。
    /// 单卡机器也保留首项，便于在"自动"与"指定该卡"之间切换。
    /// </summary>
    public IReadOnlyList<string> GpuDisplayItems
    {
        get
        {
            var items = new List<string> { "全部（取最大）" };
            IReadOnlyList<string> names = _island.GpuNames;
            for (int i = 0; i < names.Count; i++)
            {
                items.Add(names.Count > 1 ? $"GPU {i} · {names[i]}" : names[i]);
            }
            return items;
        }
    }

    /// <summary>下拉框选中项：-1 → 索引 0；GPU i → 索引 i+1。</summary>
    public int SelectedGpuComboIndex
    {
        get => _island.SelectedGpuIndex + 1;
        set
        {
            int index = value - 1;
            if (index != _island.SelectedGpuIndex && index >= -1)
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

    public bool CanChangeTheme => _island.CanChangeTheme;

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

    [RelayCommand]
    private void Close() => CloseRequested?.Invoke();
}

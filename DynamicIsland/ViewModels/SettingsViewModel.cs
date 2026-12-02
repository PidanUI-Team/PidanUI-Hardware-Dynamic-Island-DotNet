using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DynamicIsland.Models;
using DynamicIsland.Services.Interfaces;

namespace DynamicIsland.ViewModels;

/// <summary>设置面板状态：所有业务命令复用主 VM，关闭命令只作用于面板。</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly IslandViewModel _island;

    public SettingsViewModel(IslandViewModel island)
    {
        _island = island;
        // ==== 共享状态同步 ====
        // 面板与主窗共用 IslandViewModel，后台采样或右键操作后必须通知面板刷新。
        _island.PropertyChanged += (_, args) =>
        {
            switch (args.PropertyName)
            {
                case nameof(IslandViewModel.UptimeText):
                    OnPropertyChanged(nameof(UptimeText));
                    break;
                case nameof(IslandViewModel.Palette):
                    OnPropertyChanged(nameof(Palette));
                    OnPropertyChanged(nameof(SelectedThemeIndex));
                    break;
                case nameof(IslandViewModel.RefreshSeconds):
                    OnPropertyChanged(nameof(RefreshIndex));
                    OnPropertyChanged(nameof(RefreshSeconds));
                    break;
                case nameof(IslandViewModel.PhotoIntervalIndex):
                    OnPropertyChanged(nameof(PhotoIntervalIndex));
                    break;
                case nameof(IslandViewModel.PhotoOn):
                    OnPropertyChanged(nameof(PhotoOn));
                    break;
                case nameof(IslandViewModel.AutoStart):
                    OnPropertyChanged(nameof(AutoStart));
                    break;
                case nameof(IslandViewModel.FullscreenHide):
                    OnPropertyChanged(nameof(FullscreenHide));
                    break;
            }
        };
    }

    public event Action? CloseRequested;

    public IReadOnlyList<ThemeOption> Themes => _island.ThemeItems();
    public int[] RefreshRates => [1, 2, 5];
    public int[] PhotoIntervals => [10, 25, 60];

    public ThemePalette Palette => _island.Palette;
    public string UptimeText => _island.UptimeText;

    public int SelectedThemeIndex
    {
        get => Array.FindIndex(Themes.ToArray(), item => item.Key == CurrentThemeKey);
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

    public int RefreshSeconds
    {
        get => _island.RefreshSeconds;
        set => SetRefreshRateCommand.Execute(value);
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

    public int PhotoIntervalIndex
    {
        get => _island.PhotoIntervalIndex;
        set
        {
            int[] intervals = PhotoIntervals;
            if (value >= 0 && value < intervals.Length)
            {
                SetPhotoIntervalCommand.Execute(intervals[value]);
            }
        }
    }

    public bool PhotoOn
    {
        get => _island.PhotoOn;
        set => TogglePhotoModeCommand.Execute(value);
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

    public bool FullscreenHide
    {
        get => _island.FullscreenHide;
        set
        {
            if (value != _island.FullscreenHide)
            {
                ToggleFullscreenHideCommand.Execute(null);
            }
        }
    }

    public ICommand SetThemeCommand => _island.SetThemeCommand;
    public ICommand SetRefreshRateCommand => _island.SetRefreshRateCommand;
    public ICommand SetPhotoIntervalCommand => _island.SetPhotoIntervalCommand;
    public ICommand TogglePhotoModeCommand => _island.TogglePhotoModeCommand;
    public ICommand ToggleAutoStartCommand => _island.ToggleAutoStartCommand;
    public ICommand ToggleFullscreenHideCommand => _island.ToggleFullscreenHideCommand;
    public ICommand UploadPhotosCommand => _island.UploadPhotosCommand;
    public ICommand CollapseToTrayCommand => _island.CollapseToTrayCommand;
    public ICommand ExitCommand => _island.ExitCommand;

    [RelayCommand]
    private void Close() => CloseRequested?.Invoke();
}

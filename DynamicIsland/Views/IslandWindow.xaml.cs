using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using DynamicIsland.Models;
using DynamicIsland.Native;
using DynamicIsland.Services.Interfaces;
using DynamicIsland.ViewModels;

namespace DynamicIsland.Views;

/// <summary>主胶囊：透明置顶、矢量绘制、可拖动与右键菜单。</summary>
public partial class IslandWindow : Window
{
    private readonly IslandViewModel _viewModel;
    private readonly IFullscreenDetector _fullscreen;
    private nint _handle;
    private bool _positioned;
    private double _lastWidth;

    public IslandWindow(IslandViewModel viewModel, IFullscreenDetector fullscreen)
    {
        _viewModel = viewModel;
        _fullscreen = fullscreen;
        InitializeComponent();
        DataContext = viewModel;

        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _viewModel.OpenSettingsRequested += () =>
        {
            if (!IsVisible)
            {
                Show();
            }
        };
        _viewModel.HideRequested += () => SetCollapsedAppearance(true);
        _viewModel.ShowRequested += () => SetCollapsedAppearance(false);
        _viewModel.ResetPositionRequested += ResetPosition;

        // 第二实例激活透明窗口时会触发 Activated，此时才真正恢复托盘折叠状态。
        // 全屏隐藏期间即使被激活也要立刻退回隐藏外观，避免盖在全屏窗口上。
        Activated += (_, _) =>
        {
            if (_viewModel.HiddenForFullscreen)
            {
                SetCollapsedAppearance(true);
                Dispatcher.InvokeAsync(() => WindowApi.ApplyFullscreenZOrder(_handle, true, false));
                return;
            }

            if (_viewModel.Collapsed)
            {
                _viewModel.RestoreFromTrayCommand.Execute(null);
            }
        };

        BuildContextMenu();

        // ==== 拖动 ====
        // 齿轮按钮保留自己的点击命令，其余区域拖动整个窗口。
        MouseLeftButtonDown += (_, args) =>
        {
            if (IsButtonSource(args.OriginalSource as DependencyObject))
            {
                return;
            }

            DragMove();
        };

        SourceInitialized += OnSourceInitialized;
        InnerGrid.SizeChanged += (_, _) => UpdateInnerClip();
        Loaded += (_, _) =>
        {
            ApplyGeometry();
            UpdateInnerClip();
        };
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _handle = new WindowInteropHelper(this).Handle;
        _fullscreen.OwnerHandle = _handle;
    }

    /// <summary>
    /// 收进托盘时不销毁 HWND，只做全透明与忽略命中：
    /// 第二实例靠 Process.MainWindowHandle 才能找到并激活它。
    /// </summary>
    private void SetCollapsedAppearance(bool collapsed)
    {
        if (collapsed)
        {
            Opacity = 0;
            IsHitTestVisible = false;
            return;
        }

        Opacity = 1;
        IsHitTestVisible = true;
        if (!IsVisible)
        {
            Show();
        }
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(IslandViewModel.Fit) or nameof(IslandViewModel.BaseWidth))
        {
            Dispatcher.InvokeAsync(ApplyGeometry);
        }
        else if (e.PropertyName is nameof(IslandViewModel.HiddenForFullscreen))
        {
            // 全屏隐藏复用托盘折叠的外观（全透明 + 忽略命中），保留 HWND 供第二实例激活。
            SetCollapsedAppearance(_viewModel.HiddenForFullscreen || _viewModel.Collapsed);
            // Topmost 绑定和 Z 序都源自这次属性变更，延后一拍确保置底不被绑定覆盖。
            Dispatcher.InvokeAsync(() =>
                WindowApi.ApplyFullscreenZOrder(_handle, _viewModel.HiddenForFullscreen, _viewModel.IsTopmost));
        }
    }

    /// <summary>重新回到屏幕顶端中央；之后仍可自由拖动。</summary>
    private void ResetPosition()
    {
        _positioned = false;
        ApplyGeometry();
        UpdateRegion(AppConstants.StripHeight * _viewModel.Fit);
    }

    private void ApplyGeometry()
    {
        double fit = _viewModel.Fit;
        double width = _viewModel.BaseWidth * fit;
        // 列数增减只改宽度，中心点保持不变；用户拖过的位置不会被重新居中。
        if (_positioned)
        {
            Left += (_lastWidth - width) / 2;
        }

        Width = width;
        _lastWidth = width;
        Height = (AppConstants.StripHeight + AppConstants.MorphWindowPad) * fit;
        // 首次定位到顶部中央；之后用户拖动的位置不再被重算。
        if (!_positioned)
        {
            Left = (SystemParameters.PrimaryScreenWidth - Width) / 2;
            Top = AppConstants.TopOffset * fit;
            _positioned = true;
        }

        UpdateRegion(AppConstants.StripHeight * fit);
    }

    // ==== 轮换图圆角 ====
    // Border.ClipToBounds 只按矩形裁剪；给内层内容显式加圆角几何体，
    // 保证轮换图与压暗层不会露出方角，也不会盖住主题描边。
    private void UpdateInnerClip()
    {
        if (InnerGrid.ActualWidth <= 0 || InnerGrid.ActualHeight <= 0)
        {
            return;
        }

        // 内容区在描边内侧，圆角半径要扣掉描边宽度才能贴边。
        double radius = Math.Max(0, InnerBorder.CornerRadius.TopLeft - InnerBorder.BorderThickness.Left);
        InnerGrid.Clip = new RectangleGeometry(
            new Rect(0, 0, InnerGrid.ActualWidth, InnerGrid.ActualHeight),
            radius,
            radius);
    }

    private void UpdateRegion(double visibleHeight)
    {
        if (_handle == nint.Zero)
        {
            return;
        }

        try
        {
            double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            int width = Math.Max(1, (int)Math.Ceiling((Width - 2) * dip));
            int height = Math.Max(1, (int)Math.Ceiling(visibleHeight * dip));
            int radius = height / 2;
            nint region = WindowApi.CreateRoundRectRgn(0, 0, width, height, radius, radius);
            if (WindowApi.SetWindowRgn(_handle, region, true) == 0)
            {
                // 设置失败时窗口不接管区域句柄，必须手动释放，否则泄漏 GDI 对象。
                _ = WindowApi.DeleteObject(region);
            }
        }
        catch
        {
            // 区域裁剪失败时仍可用透明像素显示，忽略即可。
        }
    }

    private void BuildContextMenu()
    {
        ContextMenu menu = new() { DataContext = _viewModel };

        // 刷新频率改为折叠菜单，避免主菜单项过多；对勾在菜单打开时标记当前生效的间隔。
        MenuItem refreshMenu = new() { Header = "刷新频率" };
        List<(MenuItem Item, int Seconds)> refreshEntries =
        [
            (Menu("1 秒", _viewModel.SetRefreshRateCommand, 1), 1),
            (Menu("2 秒", _viewModel.SetRefreshRateCommand, 2), 2),
            (Menu("5 秒", _viewModel.SetRefreshRateCommand, 5), 5),
        ];
        foreach ((MenuItem item, _) in refreshEntries)
        {
            refreshMenu.Items.Add(item);
        }

        menu.Items.Add(refreshMenu);

        // 多显卡机型提供逐卡切换显示；单卡（或名称枚举失败）不展示该菜单。
        MenuItem? gpuMenu = null;
        if (_viewModel.HasMultipleGpus)
        {
            gpuMenu = new() { Header = "GPU 显示" };
            gpuMenu.Items.Add(new MenuItem
            {
                Header = "全部（取最大）",
                IsCheckable = true,
                Command = _viewModel.SelectGpuCommand,
                CommandParameter = -1,
            });
            IReadOnlyList<string> gpuNames = _viewModel.GpuNames;
            for (int i = 0; i < gpuNames.Count; i++)
            {
                gpuMenu.Items.Add(new MenuItem
                {
                    Header = $"GPU {i} · {gpuNames[i]}",
                    IsCheckable = true,
                    Command = _viewModel.SelectGpuCommand,
                    CommandParameter = i,
                });
            }

            menu.Items.Add(gpuMenu);
        }

        menu.Items.Add(new Separator());

        MenuItem themeMenu = new() { Header = "主题" };
        themeMenu.SetBinding(MenuItem.IsEnabledProperty,
            new System.Windows.Data.Binding(nameof(IslandViewModel.CanChangeTheme)));
        List<(MenuItem Item, string Key)> themeEntries = [];
        foreach (ThemeOption option in _viewModel.ThemeItems())
        {
            MenuItem item = Menu(option.Label, _viewModel.SetThemeCommand, option.Key);
            themeEntries.Add((item, option.Key));
            themeMenu.Items.Add(item);
        }

        menu.Items.Add(themeMenu);

        // 频率/主题/GPU 的对勾都取自 VM 状态，无法直接绑定，统一在每次打开菜单时同步。
        menu.Opened += (_, _) =>
        {
            foreach ((MenuItem item, int seconds) in refreshEntries)
            {
                item.IsChecked = seconds == _viewModel.RefreshSeconds;
            }

            if (gpuMenu is not null)
            {
                foreach (object child in gpuMenu.Items)
                {
                    if (child is MenuItem entry && entry.CommandParameter is int index)
                    {
                        entry.IsChecked = index == _viewModel.SelectedGpuIndex;
                    }
                }
            }

            string themeKey = _viewModel.CurrentThemeKey;
            foreach ((MenuItem item, string key) in themeEntries)
            {
                item.IsChecked = key == themeKey;
            }
        };

        MenuItem autoStart = new() { Header = "开机自启动" };
        autoStart.SetBinding(MenuItem.IsCheckedProperty,
            new System.Windows.Data.Binding(nameof(IslandViewModel.AutoStart))
            { Mode = System.Windows.Data.BindingMode.TwoWay });
        autoStart.Command = _viewModel.ToggleAutoStartCommand;
        menu.Items.Add(autoStart);

        MenuItem fullscreenHide = new() { Header = "全屏时自动隐藏" };
        fullscreenHide.SetBinding(MenuItem.IsCheckedProperty,
            new System.Windows.Data.Binding(nameof(IslandViewModel.FullscreenHide))
            { Mode = System.Windows.Data.BindingMode.TwoWay });
        fullscreenHide.SetBinding(MenuItem.IsEnabledProperty,
            new System.Windows.Data.Binding(nameof(IslandViewModel.CanFullscreenHide)));
        fullscreenHide.Command = _viewModel.ToggleFullscreenHideCommand;
        menu.Items.Add(fullscreenHide);

        MenuItem photoRotate = new() { Header = "图片轮换", IsCheckable = true };
        photoRotate.SetBinding(MenuItem.IsCheckedProperty,
            new System.Windows.Data.Binding(nameof(IslandViewModel.PhotoOn))
            { Mode = System.Windows.Data.BindingMode.TwoWay });
        photoRotate.Click += (_, _) => _viewModel.TogglePhotoModeCommand.Execute(photoRotate.IsChecked);
        menu.Items.Add(photoRotate);

        menu.Items.Add(new Separator());
        menu.Items.Add(Menu("重置灵动岛位置", _viewModel.ResetPositionCommand));
        menu.Items.Add(Menu("更多设置…", _viewModel.OpenSettingsCommand));
        menu.Items.Add(new Separator());
        menu.Items.Add(Menu("上传轮换图…", _viewModel.UploadPhotosCommand));
        MenuItem nextPhoto = Menu("下一张图片", _viewModel.NextPhotoCommand);
        nextPhoto.SetBinding(MenuItem.IsEnabledProperty,
            new System.Windows.Data.Binding(nameof(IslandViewModel.PhotoOn)));
        menu.Items.Add(nextPhoto);
        menu.Items.Add(Menu("问题反馈 / 生成报告", _viewModel.OpenReportCommand));
#if DEBUG
        menu.Items.Add(Menu("手动抛出测试异常（调试）", _viewModel.ThrowNewExceptionCommand));
#endif
        menu.Items.Add(new Separator());
        menu.Items.Add(Menu("收起为托盘图标", _viewModel.CollapseToTrayCommand));
        menu.Items.Add(Menu("退出", _viewModel.ExitCommand));
        ContextMenu = menu;

        PreviewMouseRightButtonDown += (sender, args) =>
        {
            if (sender is IslandWindow window && window.ContextMenu is ContextMenu contextMenu)
            {
                contextMenu.PlacementTarget = window;
                contextMenu.IsOpen = true;
                args.Handled = true;
            }
        };
    }

    private static bool IsButtonSource(DependencyObject? source)
    {
        while (source is not null && source is not Button)
        {
            source = VisualTreeHelper.GetParent(source);
        }

        return source is Button;
    }

    private static MenuItem Menu(string header, System.Windows.Input.ICommand command, object? parameter = null)
        => new() { Header = header, Command = command, CommandParameter = parameter };
}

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
    private double _pressX;
    private double _pressVelocity;
    private bool _pressed;
    private double _lastFrameTime;
    private bool _positioned;
    // 按压动画只改 Y，变换对象缓存复用，避免每帧新建导致渲染管线持续失效。
    private readonly TranslateTransform _pressTransform = new(0, 0);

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

        // 第二实例激活透明窗口时会触发 Activated，此时才真正恢复托盘折叠状态。
        Activated += (_, _) =>
        {
            if (_viewModel.Collapsed || _viewModel.HiddenForFullscreen)
            {
                _viewModel.RestoreFromTrayCommand.Execute(null);
            }
        };

        BuildContextMenu();
        // 按住齿轮按钮时不做下沉反馈，避免与设置面板的打开动作叠加。
        PreviewMouseLeftButtonDown += (_, args) =>
        {
            _pressed = !IsButtonSource(args.OriginalSource as DependencyObject);
        };
        PreviewMouseLeftButtonUp += (_, _) => _pressed = false;

        // ==== 拖动 ====
        // 齿轮按钮保留自己的点击命令，其余区域拖动整个窗口。
        MouseLeftButtonDown += (_, args) =>
        {
            if (IsButtonSource(args.OriginalSource as DependencyObject))
            {
                return;
            }

            _pressed = false;
            DragMove();
        };
        MouseLeave += (_, _) => _pressed = false;

        SourceInitialized += OnSourceInitialized;
        BodyGrid.RenderTransform = _pressTransform;
        InnerGrid.SizeChanged += (_, _) => UpdateInnerClip();
        Loaded += (_, _) =>
        {
            ApplyGeometry();
            UpdateInnerClip();
            CompositionTarget.Rendering += OnRendering;
        };
        Unloaded += (_, _) => CompositionTarget.Rendering -= OnRendering;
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
    }

    private void ApplyGeometry()
    {
        double fit = _viewModel.Fit;
        Width = _viewModel.BaseWidth * fit;
        Height = (AppConstants.StripHeight + AppConstants.MorphWindowPad) * fit;
        // 首次定位到顶部中央；之后用户拖动的位置不再被重算。
        if (!_positioned)
        {
            Left = (SystemParameters.PrimaryScreenWidth - Width) / 2;
            Top = AppConstants.TopOffset * fit;
            _positioned = true;
        }

        UpdateRegion(AppConstants.StripHeight);
    }

    // ==== 按下手感 ====
    // 悬停形变已移除；这里只保留按下时内容轻微下沉，不改动窗口高度。
    private void OnRendering(object? sender, EventArgs e)
    {
        double now = ((RenderingEventArgs)e).RenderingTime.TotalSeconds;
        double dt = _lastFrameTime <= 0 ? 0.016 : Math.Clamp(now - _lastFrameTime, 0.008, 0.032);
        _lastFrameTime = now;

        // 弹簧静止且无按压时直接跳过本帧，让 CompositionTarget.Rendering 管线回到空闲。
        if (!_pressed && _pressX == 0 && _pressVelocity == 0)
        {
            return;
        }

        double pressTarget = _pressed ? 1 : 0;
        _pressVelocity += ((pressTarget - _pressX) * AppConstants.SpringK - _pressVelocity * AppConstants.SpringD) * dt;
        _pressX += _pressVelocity * dt;

        if (Math.Abs(_pressX - pressTarget) < 0.004 && Math.Abs(_pressVelocity) < 0.04)
        {
            _pressX = pressTarget;
            _pressVelocity = 0;
        }

        _pressTransform.Y = AppConstants.PressDip * Math.Clamp(_pressX, 0, 1.1);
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

        // 刷新频率改为折叠菜单，避免主菜单项过多。
        MenuItem refreshMenu = new() { Header = "刷新频率" };
        refreshMenu.Items.Add(Menu("1 秒", _viewModel.SetRefreshRateCommand, 1));
        refreshMenu.Items.Add(Menu("2 秒", _viewModel.SetRefreshRateCommand, 2));
        refreshMenu.Items.Add(Menu("5 秒", _viewModel.SetRefreshRateCommand, 5));
        menu.Items.Add(refreshMenu);
        menu.Items.Add(new Separator());

        MenuItem themeMenu = new() { Header = "主题" };
        themeMenu.SetBinding(MenuItem.IsEnabledProperty,
            new System.Windows.Data.Binding(nameof(IslandViewModel.CanChangeTheme)));
        foreach (ThemeOption option in _viewModel.ThemeItems())
        {
            themeMenu.Items.Add(Menu(option.Label, _viewModel.SetThemeCommand, option.Key));
        }
        menu.Items.Add(themeMenu);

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
        fullscreenHide.Command = _viewModel.ToggleFullscreenHideCommand;
        menu.Items.Add(fullscreenHide);

        MenuItem photoRotate = new() { Header = "图片轮换", IsCheckable = true };
        photoRotate.SetBinding(MenuItem.IsCheckedProperty,
            new System.Windows.Data.Binding(nameof(IslandViewModel.PhotoOn))
            { Mode = System.Windows.Data.BindingMode.TwoWay });
        photoRotate.Click += (_, _) => _viewModel.TogglePhotoModeCommand.Execute(photoRotate.IsChecked);
        menu.Items.Add(photoRotate);

        menu.Items.Add(new Separator());
        menu.Items.Add(Menu("上传轮换图…", _viewModel.UploadPhotosCommand));
        MenuItem nextPhoto = Menu("下一张图片", _viewModel.NextPhotoCommand);
        nextPhoto.SetBinding(MenuItem.IsEnabledProperty,
            new System.Windows.Data.Binding(nameof(IslandViewModel.PhotoOn)));
        menu.Items.Add(nextPhoto);
        menu.Items.Add(Menu("问题反馈 / 生成报告", _viewModel.OpenReportCommand));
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

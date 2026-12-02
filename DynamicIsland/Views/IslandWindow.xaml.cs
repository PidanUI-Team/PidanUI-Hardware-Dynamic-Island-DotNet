using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using DynamicIsland.Models;
using DynamicIsland.Native;
using DynamicIsland.Services.Interfaces;
using DynamicIsland.ViewModels;

namespace DynamicIsland.Views;

/// <summary>主胶囊：透明置顶、矢量绘制、弹簧形变与右键菜单。</summary>
public partial class IslandWindow : Window
{
    private readonly IslandViewModel _viewModel;
    private readonly IFullscreenDetector _fullscreen;
    private nint _handle;
    private double _morphX;
    private double _morphVelocity;
    private double _pressX;
    private double _pressVelocity;
    private bool _hovered;
    private bool _pressed;
    private double _lastFrameTime;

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
        _viewModel.HideRequested += Hide;
        _viewModel.ShowRequested += Show;

        BuildContextMenu();
        MouseEnter += (_, _) => _hovered = true;
        MouseLeave += (_, _) => { _hovered = false; _pressed = false; };
        PreviewMouseLeftButtonDown += (_, _) => _pressed = true;
        PreviewMouseLeftButtonUp += (_, _) => _pressed = false;

        SourceInitialized += OnSourceInitialized;
        Loaded += (_, _) =>
        {
            ApplyGeometry();
            CompositionTarget.Rendering += OnRendering;
        };
        Unloaded += (_, _) => CompositionTarget.Rendering -= OnRendering;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _handle = new WindowInteropHelper(this).Handle;
        _fullscreen.OwnerHandle = _handle;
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
        Height = (AppConstants.StripHeight + AppConstants.MorphGrow + AppConstants.MorphWindowPad) * fit;
        Left = (SystemParameters.PrimaryScreenWidth - Width) / 2;
        Top = AppConstants.TopOffset * fit;
        UpdateRegion(AppConstants.StripHeight);
    }

    // ==== 弹簧积分 ====
    // 与 Python 版相同的半隐式欧拉：每帧只改几何与变换，不重新生成位图。
    private void OnRendering(object? sender, EventArgs e)
    {
        double now = ((RenderingEventArgs)e).RenderingTime.TotalSeconds;
        double dt = _lastFrameTime <= 0 ? 0.016 : Math.Clamp(now - _lastFrameTime, 0.008, 0.032);
        _lastFrameTime = now;

        double morphTarget = _hovered ? 1 : 0;
        _morphVelocity += ((morphTarget - _morphX) * AppConstants.SpringK - _morphVelocity * AppConstants.SpringD) * dt;
        _morphX += _morphVelocity * dt;

        double pressTarget = _pressed ? 1 : 0;
        _pressVelocity += ((pressTarget - _pressX) * AppConstants.SpringK - _pressVelocity * AppConstants.SpringD) * dt;
        _pressX += _pressVelocity * dt;

        if (Math.Abs(_morphX - morphTarget) < 0.004 && Math.Abs(_morphVelocity) < 0.04)
        {
            _morphX = morphTarget;
            _morphVelocity = 0;
        }

        if (Math.Abs(_pressX - pressTarget) < 0.004 && Math.Abs(_pressVelocity) < 0.04)
        {
            _pressX = pressTarget;
            _pressVelocity = 0;
        }

        double height = AppConstants.StripHeight
                      + AppConstants.MorphGrow * Math.Clamp(_morphX, 0, 1.12);
        OuterBorder.Height = height;
        double offset = (height - AppConstants.StripHeight) / 2
                      + AppConstants.PressDip * Math.Clamp(_pressX, 0, 1.1);
        BodyGrid.RenderTransform = new TranslateTransform(0, offset);
        UpdateRegion(height);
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
            WindowApi.SetWindowRgn(
                _handle,
                WindowApi.CreateRoundRectRgn(0, 0, width, height, radius, radius),
                true);
        }
        catch
        {
            // 区域裁剪失败时仍可用透明像素显示，忽略即可。
        }
    }

    private void BuildContextMenu()
    {
        ContextMenu menu = new() { DataContext = _viewModel };
        menu.Items.Add(new MenuItem { Header = "刷新频率", IsEnabled = false });
        menu.Items.Add(Menu("1 秒", _viewModel.SetRefreshRateCommand, 1));
        menu.Items.Add(Menu("2 秒", _viewModel.SetRefreshRateCommand, 2));
        menu.Items.Add(Menu("5 秒", _viewModel.SetRefreshRateCommand, 5));
        menu.Items.Add(new Separator());

        MenuItem themeMenu = new() { Header = "主题" };
        foreach ((string key, string label) in _viewModel.ThemeItems())
        {
            themeMenu.Items.Add(Menu(label, _viewModel.SetThemeCommand, key));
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
        menu.Items.Add(Menu("下一张图片", _viewModel.NextPhotoCommand));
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

    private static MenuItem Menu(string header, System.Windows.Input.ICommand command, object? parameter = null)
        => new() { Header = header, Command = command, CommandParameter = parameter };
}

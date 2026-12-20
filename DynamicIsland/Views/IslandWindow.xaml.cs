using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Microsoft.Win32;
using DynamicIsland.Models;
using DynamicIsland.Native;
using DynamicIsland.ViewModels;

namespace DynamicIsland.Views;

/// <summary>主胶囊：透明、按配置置顶、矢量绘制、可拖动与右键菜单。</summary>
public partial class IslandWindow : Window
{
    private readonly IslandViewModel _viewModel;
    private nint _handle;
    private bool _positioned;
    // 窗口已关闭：此后再 Show / 改区域 / 取句柄都会抛 InvalidOperationException，必须先拦掉。
    private bool _closed;
    // 收进托盘期间窗口区域被清空；列数/DPI 变化触发的 ApplyGeometry 不能把区域重建回来。
    private bool _collapsed;
    private double _lastWidth;
    // 当前可见高度（DIP）：DPI 变化后要按同一高度重建区域，缓存下来免去重复推算。
    private double _visibleHeight;
    private MenuItem? _photoRotateItem;

    /// <summary>
    /// 已缓存的 HWND（SourceInitialized 时取得，Closed 后归零）。
    /// 对外一律用这个而不是 WindowInteropHelper.EnsureHandle：窗口关闭后 EnsureHandle 会抛
    /// “关闭窗口后…也无法调用 WindowInteropHelper.EnsureHandle”，对尚未创建的窗口则会顺手 CreateWindow。
    /// </summary>
    public nint Handle => _handle;

    /// <summary>窗口是否已关闭：关闭后不能 Show、不能改区域，也不能再当作激活目标。</summary>
    public bool IsClosed => _closed;

    public IslandWindow(IslandViewModel viewModel)
    {
        _viewModel = viewModel;
        InitializeComponent();
        DataContext = viewModel;

        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _viewModel.OpenSettingsRequested += () =>
        {
            // 关闭流程中（退出/重启）不再尝试显示，否则 Show 会抛“关闭窗口后无法设置可见性”。
            if (!_closed && !IsVisible)
            {
                Show();
            }
        };
        _viewModel.HideRequested += () => SetCollapsedAppearance(true);
        _viewModel.ShowRequested += () => SetCollapsedAppearance(false);
        _viewModel.ResetPositionRequested += ResetPosition;
        // 不再用窗口 Activated 恢复托盘折叠：从托盘打开模态设置后关闭，焦点回到主窗也会触发 Activated，
        // 会把用户没有点恢复的灵动岛弹出来。第二实例激活由 App.ActivateMainWindow 显式调用 RestoreFromTray。

        BuildContextMenu();
        try
        {
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        }
        catch
        {
            // 非交互会话无法挂接系统事件时忽略，不影响主窗口。
        }

        Closed += (_, _) =>
        {
            // 必须先置位：Closed 之后托盘点“显示灵动岛”、第二实例激活、VM 的属性通知都可能排队进来，
            // 它们都会命中 SetCollapsedAppearance / ApplyGeometry。
            _closed = true;
            _handle = nint.Zero;

            try
            {
                SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            }
            catch
            {
                // 与挂接失败同理。
            }

            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _viewModel.PropertyChanged -= OnPhotoOnPropertyChanged;
        };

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
    }

    /// <summary>
    /// 收进托盘时不销毁 HWND，只清空窗口区域与忽略命中：
    /// 第二实例靠 Process.MainWindowHandle 才能找到并激活它。
    /// 禁用 AllowsTransparency 后窗口非 layered，Opacity=0 不再隐形，改用空窗口区域。
    /// </summary>
    private void SetCollapsedAppearance(bool collapsed)
    {
        // 窗口已关闭时任何方向都不能再动：Show() 会抛“关闭窗口后无法设置可见性”，
        // 窗口区域/置前也只剩已销毁的句柄可写。
        if (_closed)
        {
            return;
        }

        _collapsed = collapsed;
        if (collapsed)
        {
            ClearRegion();
            IsHitTestVisible = false;
            return;
        }

        IsHitTestVisible = true;
        if (!IsVisible)
        {
            Show();
        }

        // 恢复时重建圆角区域：收起期间区域被清空，不重建窗口会整块显示（含方角）。
        if (_handle != nint.Zero)
        {
            UpdateRegion(_visibleHeight);
        }

        // 从托盘恢复时置前：Topmost 关闭时窗口可能被其他窗口盖住，仅恢复区域用户看不到变化。
        Activate();
        WindowApi.BringToFront(_handle);
    }

    /// <summary>把窗口区域设为空矩形，让整个 HWND 不可见但仍可被第二实例按句柄激活。</summary>
    private void ClearRegion()
    {
        if (_handle == nint.Zero)
        {
            return;
        }

        try
        {
            nint region = WindowApi.CreateRectRgn(0, 0, 0, 0);
            if (region == nint.Zero)
            {
                return;
            }

            if (WindowApi.SetWindowRgn(_handle, region, true) == 0)
            {
                // 设置失败时窗口不接管区域句柄，必须手动释放，否则泄漏 GDI 对象。
                _ = WindowApi.DeleteObject(region);
            }
        }
        catch
        {
            // 与 UpdateRegion 同理：区域操作失败不影响托盘逻辑。
        }
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (_closed)
        {
            // 关闭后主 VM 仍可能收到配置/采样通知（退出收尾期间尤甚）：不再重算几何。
            return;
        }

        if (e.PropertyName is nameof(IslandViewModel.Fit) or nameof(IslandViewModel.BaseWidth))
        {
            // 缩放（灵动岛大小）与列数变化都会让窗口以中心为基准变宽：用户把胶囊拖到屏幕边缘后再放大，
            // 两侧会各扩出 1/2 增量而越出屏幕，因此几何重算后统一夹回可见区域。
            Dispatcher.InvokeAsync(ApplyGeometryAndClamp);
        }
    }

    /// <summary>重算几何后把窗口夹回可见虚拟屏幕区域：放大倍率、列数增减与 DPI 变化共用。</summary>
    private void ApplyGeometryAndClamp()
    {
        if (_closed)
        {
            return;
        }

        ApplyGeometry();
        ClampToVisibleScreen();
    }

    /// <summary>重新回到屏幕顶端中央；之后仍可自由拖动。</summary>
    private void ResetPosition()
    {
        if (_closed)
        {
            return;
        }

        _positioned = false;
        ApplyGeometry();
    }

    /// <summary>显示器 DPI 变化时重建窗口区域：区域按设备像素创建，不重建会沿用旧比例导致边缘被切。</summary>
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        UpdateRegion(_visibleHeight);
    }

    /// <summary>系统显示设置变化（分辨率、缩放、主屏切换）事件，可能来自后台线程，切回 UI 线程处理。</summary>
    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.HasShutdownStarted)
        {
            return;
        }

        _ = Dispatcher.InvokeAsync(() => HandleDisplaySettingsChanged());
    }

    /// <summary>重新计算缩放并把窗口夹回可见的虚拟屏幕区域，避免窗口停在已断开的显示器上。</summary>
    private void HandleDisplaySettingsChanged()
    {
        _viewModel.RefreshScreenMetrics();
        ApplyGeometryAndClamp();
    }

    /// <summary>
    /// 把窗口位置夹回可见虚拟屏幕区域：窗口完全落在可见区域外（例如所在副屏被拔掉）时回到主屏顶部中央，
    /// 否则按可见范围收紧 Left/Top。缩放或列数变化后也要调用，否则放大后的窗口会越出屏幕边缘。
    /// </summary>
    private void ClampToVisibleScreen()
    {
        // 未定位时刚由 ApplyGeometry 居中摆放，不需要再夹。
        if (!_positioned)
        {
            return;
        }

        double left = SystemParameters.VirtualScreenLeft;
        double top = SystemParameters.VirtualScreenTop;
        double right = left + SystemParameters.VirtualScreenWidth;
        double bottom = top + SystemParameters.VirtualScreenHeight;
        double width = Width > 0 ? Width : _lastWidth;
        double height = Height > 0
            ? Height
            : (AppConstants.StripHeight + AppConstants.MorphWindowPad) * _viewModel.Fit;

        // 窗口完全落在可见区域之外（例如所在副屏被拔掉）：回到主屏顶部中央。
        if (Left + width <= left || Left >= right || Top + height <= top || Top >= bottom)
        {
            _positioned = false;
            ApplyGeometry();
            return;
        }

        Left = Math.Min(Math.Max(Left, left), Math.Max(left, right - width));
        Top = Math.Min(Math.Max(Top, top), Math.Max(top, bottom - height));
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

        _visibleHeight = AppConstants.StripHeight * fit;
        UpdateRegion(_visibleHeight);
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
        // 收进托盘期间区域被清空，列数/DPI 变化的重算必须跳过，否则会把窗口重新显示出来。
        if (_collapsed || _handle == nint.Zero || visibleHeight <= 0)
        {
            return;
        }

        try
        {
            double fit = _viewModel.Fit;
            double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            // 外框在窗口内垂直居中：窗口高 (StripHeight + MorphWindowPad) * fit，
            // 外框高 visibleHeight，上下各留 (Height - visibleHeight) / 2。
            // 区域必须对准外框而非窗口左上角，否则下缘会被裁掉；右缘留足整宽向上取整。
            double topDip = Math.Max(0, (Height - visibleHeight) / 2);
            int top = (int)Math.Floor(topDip * dip);
            int bottom = (int)Math.Ceiling((topDip + visibleHeight) * dip);
            int right = (int)Math.Ceiling(Width * dip);
            int height = Math.Max(1, bottom - top);

            // CreateRoundRectRgn 的椭圆参数是直径不是半径：外框 CornerRadius=22 缩放后
            // 直径 = 44 = 胶囊整高，与绘制外框的圆角完全一致。
            int ellipse = Math.Min(height, (int)Math.Round(OuterBorder.CornerRadius.TopLeft * fit * dip * 2));
            nint region = WindowApi.CreateRoundRectRgn(0, top, right, bottom, ellipse, ellipse);
            if (region == nint.Zero)
            {
                // 创建失败时 SetWindowRgn 会把 0 当成"取消区域"，白等一次系统调用。
                return;
            }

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

        // 多显卡机型提供逐卡切换显示；只列采样能正常工作的卡，过滤 DXGI 目录里的同名降级卡。
        // 有效卡集合在首帧采样后才确定，故在菜单打开时按最新状态重建，而不是构造时固定。
        MenuItem? gpuMenu = null;
        if (_viewModel.GpuNames.Count > 1)
        {
            gpuMenu = new() { Header = "GPU 显示" };
            RefreshGpuMenu(gpuMenu);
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

        // 轮换图集合会随上传/删除变化，打开菜单时按最新列表重建并对勾当前图。
        MenuItem selectPhotoMenu = new() { Header = "选择轮换图" };

        // 频率/主题/GPU 的对勾都取自 VM 状态，无法直接绑定，统一在每次打开菜单时同步。
        menu.Opened += (_, _) =>
        {
            RefreshSelectPhotoMenu(selectPhotoMenu);

            foreach ((MenuItem item, int seconds) in refreshEntries)
            {
                item.IsChecked = seconds == _viewModel.RefreshSeconds;
            }

            if (gpuMenu is not null)
            {
                // 有效卡集合可能在首帧后才确定，每次打开都按最新状态重建。
                RefreshGpuMenu(gpuMenu);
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

        // 关闭置顶后灵动岛不再压在 Z 序顶部，全屏应用会自然盖住它。
        MenuItem topmost = new() { Header = "置顶灵动岛" };
        topmost.SetBinding(MenuItem.IsCheckedProperty,
            new System.Windows.Data.Binding(nameof(IslandViewModel.IsTopmost))
            { Mode = System.Windows.Data.BindingMode.TwoWay });
        topmost.Command = _viewModel.ToggleTopmostCommand;
        menu.Items.Add(topmost);

        MenuItem photoRotate = new() { Header = "图片背景", IsCheckable = true };
        _photoRotateItem = photoRotate;

        // 勾选状态只跟随 VM，不再双向绑定：绑定会绕过命令直接把 PhotoOn 改成目标值，
        // 命令再读 IsChecked 时已经被绑定期改过一次，容易出现"点了没反应/反着来"。
        // 处理器用具名方法保存，窗口关闭时可退订，避免匿名 lambda 无法解除订阅。
        void SyncPhotoCheck() => photoRotate.IsChecked = _viewModel.PhotoOn;
        _viewModel.PropertyChanged += OnPhotoOnPropertyChanged;
        photoRotate.Click += (_, _) =>
        {
            // 用当前真实状态取反，菜单项自己的 IsChecked 只是展示。
            _viewModel.TogglePhotoModeCommand.Execute(!_viewModel.PhotoOn);
            SyncPhotoCheck();
        };
        menu.Items.Add(photoRotate);
        SyncPhotoCheck();

        menu.Items.Add(new Separator());
        menu.Items.Add(Menu("重置灵动岛位置", _viewModel.ResetPositionCommand));
        menu.Items.Add(Menu("更多设置…", _viewModel.OpenSettingsCommand));
        menu.Items.Add(new Separator());
        menu.Items.Add(Menu("上传背景图…", _viewModel.UploadPhotosCommand));
        menu.Items.Add(selectPhotoMenu);
        MenuItem nextPhoto = Menu("下一张图片", _viewModel.NextPhotoCommand);
        nextPhoto.SetBinding(MenuItem.IsEnabledProperty,
            new System.Windows.Data.Binding(nameof(IslandViewModel.PhotoOn)));
        menu.Items.Add(nextPhoto);
        menu.Items.Add(Menu("问题反馈 / 生成报告", _viewModel.OpenReportCommand));
#if DEBUG
        // 调试项统一收进折叠菜单，避免误触；整段只在 DEBUG 构建里编译，Release 产物中不存在。
        MenuItem debugMenu = new() { Header = "调试功能" };
        debugMenu.Items.Add(Menu("手动抛出测试异常（调试）", _viewModel.ThrowNewExceptionCommand));
        debugMenu.Items.Add(Menu("触发不可恢复异常（调试）", _viewModel.ThrowFatalExceptionCommand));
        debugMenu.Items.Add(new Separator());
        // 冻结平时只由"窗口隐藏"和"致命异常"被动触发，这两项用于手动验证定格与恢复。
        debugMenu.Items.Add(Menu("冻结采样（调试）", _viewModel.FreezeSamplingDebugCommand));
        debugMenu.Items.Add(Menu("恢复采样（调试）", _viewModel.ResumeSamplingDebugCommand));
        menu.Items.Add(debugMenu);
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

    /// <summary>
    /// 重建 GPU 子菜单：首项"全部（取最大）"，其后只列采样有效的卡，
    /// CommandParameter 用目录索引（与采样数组、配置一致），不用展示序号。
    /// </summary>
    private void RefreshGpuMenu(MenuItem gpuMenu)
    {
        gpuMenu.Items.Clear();
        gpuMenu.Items.Add(new MenuItem
        {
            Header = "全部（取最大）",
            IsCheckable = true,
            Command = _viewModel.SelectGpuCommand,
            CommandParameter = -1,
        });

        IReadOnlyList<string> names = _viewModel.GpuNames;
        IReadOnlyList<int> usable = _viewModel.UsableGpuIndices;
        bool multi = usable.Count > 1;
        foreach (int index in usable)
        {
            if (index < 0 || index >= names.Count)
            {
                continue;
            }
            gpuMenu.Items.Add(new MenuItem
            {
                Header = multi ? $"GPU {index} · {names[index]}" : names[index],
                IsCheckable = true,
                Command = _viewModel.SelectGpuCommand,
                CommandParameter = index,
            });
        }
    }

    /// <summary>
    /// 重建「选择轮换图」子菜单：按目录顺序列出全部图片并对勾当前图，
    /// 点击任一项直接用 SelectPhotoCommand 跳到该张。
    /// </summary>
    private void RefreshSelectPhotoMenu(MenuItem selectPhotoMenu)
    {
        // 文件列表由 PhotoService 的文件监视器在变化时同步（通过 FilesChanged 通知 VM），
        // 这里只按 VM 的最新数据重建菜单，避免每次打开都轮询磁盘。
        selectPhotoMenu.Items.Clear();
        IReadOnlyList<string> names = _viewModel.PhotoNames;
        int current = _viewModel.CurrentPhotoIndex;
        for (int index = 0; index < names.Count; index++)
        {
            int captured = index;
            selectPhotoMenu.Items.Add(new MenuItem
            {
                Header = names[index],
                IsCheckable = true,
                IsChecked = index == current,
                Command = _viewModel.SelectPhotoCommand,
                CommandParameter = captured,
            });
        }

        // 图片背景关闭时不可选择；无可用图片时同样置灰。
        selectPhotoMenu.IsEnabled = _viewModel.PhotoOn && names.Count > 0;
    }

    private void OnPhotoOnPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(IslandViewModel.PhotoOn) && _photoRotateItem is not null)
        {
            _photoRotateItem.IsChecked = _viewModel.PhotoOn;
        }
    }

    private static bool IsButtonSource(DependencyObject? source)
    {
        while (source is not null && source is not Button)
        {
            // OriginalSource 可能是 Run 这类 FrameworkContentElement，没有 Visual 父级，
            // 直接走 VisualTreeHelper.GetParent 会抛 InvalidOperationException，这里按类型分流。
            source = source is Visual or Visual3D
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }

        return source is Button;
    }

    private static MenuItem Menu(string header, System.Windows.Input.ICommand command, object? parameter = null)
        => new() { Header = header, Command = command, CommandParameter = parameter };
}

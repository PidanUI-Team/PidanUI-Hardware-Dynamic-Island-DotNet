using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using DynamicIsland.Services.Interfaces;
using Hardcodet.Wpf.TaskbarNotification;

namespace DynamicIsland.Services;

/// <summary>系统托盘图标；收起后主胶囊隐藏，托盘保持可见。</summary>
public sealed class TrayService : ITrayService
{
    private TaskbarIcon? _icon;
    private Func<bool>? _canNextPhoto;
    private Func<string>? _tooltipText;
    private MenuItem? _nextPhotoItem;

    public void Initialize(
        Action onRestore,
        Action onSettings,
        Action onNextPhoto,
        Action onUpload,
        Action onExit,
        Func<bool> canNextPhoto,
        Func<string> tooltipText)
    {
        if (_icon is not null)
        {
            return;
        }

        _canNextPhoto = canNextPhoto;
        _tooltipText = tooltipText;
        _icon = new TaskbarIcon
        {
            ToolTipText = "灵动岛 · 硬件状态",
            Visibility = Visibility.Collapsed,
        };

        try
        {
            string iconPath = Path.Combine(AppContext.BaseDirectory, "Resources", "island.ico");
            _icon.IconSource = new BitmapImage(new Uri(iconPath, UriKind.Absolute));
        }
        catch
        {
            // 图标缺失时托盘仍可工作，只是显示为默认图标。
        }

        ContextMenu menu = new();
        menu.Items.Add(MenuItem("显示灵动岛", onRestore));
        menu.Items.Add(MenuItem("设置…", onSettings));
        menu.Items.Add(new Separator());
        _nextPhotoItem = MenuItem("下一张图片", onNextPhoto);
        menu.Items.Add(_nextPhotoItem);
        menu.Items.Add(MenuItem("上传轮换图…", onUpload));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuItem("退出", onExit));
        _icon.ContextMenu = menu;
        _icon.TrayMouseDoubleClick += (_, _) => onRestore();

        // 菜单与提示都在展开前取一次状态/快照，不做持续更新。
        _icon.PreviewTrayContextMenuOpen += (_, _) =>
        {
            if (_nextPhotoItem is not null)
            {
                _nextPhotoItem.IsEnabled = _canNextPhoto?.Invoke() ?? false;
            }
        };
        _icon.PreviewTrayToolTipOpen += (_, _) =>
        {
            if (_icon is not null && _tooltipText is not null)
            {
                // 标题在上、快照摘要在下；提示弹出时只取一次。
                _icon.ToolTipText = $"灵动岛 · 硬件状态{Environment.NewLine}{_tooltipText()}";
            }
        };
    }

    public void Show()
    {
        _icon?.Visibility = Visibility.Visible;
    }

    public void Hide()
    {
        _icon?.Visibility = Visibility.Collapsed;
    }

    public void Dispose()
    {
        _icon?.Dispose();
        _icon = null;
        _nextPhotoItem = null;
        _canNextPhoto = null;
        _tooltipText = null;
    }

    private static MenuItem MenuItem(string header, Action action)
    {
        MenuItem item = new() { Header = header };
        item.Click += (_, _) => action();
        return item;
    }
}

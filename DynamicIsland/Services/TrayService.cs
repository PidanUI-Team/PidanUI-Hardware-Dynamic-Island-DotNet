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

    public void Initialize(
        Action onRestore,
        Action onSettings,
        Action onExit)
    {
        if (_icon is not null)
        {
            return;
        }

        _icon = new TaskbarIcon
        {
            ToolTipText = "PidanUI 硬件监控灵动岛",
            Visibility = Visibility.Collapsed,
        };

        try
        {
            // 图标已作为 WPF 嵌入资源打包进程序集，用带程序集名的 pack URI 读取，
            // 不依赖外挂 Resources 目录，也不受入口程序集解析影响。
            _icon.IconSource = new BitmapImage(
                new Uri("pack://application:,,,/PidanUI_DynamicIsland;component/Resources/island.ico"));
        }
        catch
        {
            // 图标缺失时托盘仍可工作，只是显示为默认图标。
        }

        ContextMenu menu = new();
        menu.Items.Add(MenuItem("显示灵动岛", onRestore));
        menu.Items.Add(MenuItem("设置…", onSettings));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuItem("退出", onExit));
        _icon.ContextMenu = menu;
        _icon.TrayMouseDoubleClick += (_, _) => onRestore();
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
    }

    private static MenuItem MenuItem(string header, Action action)
    {
        MenuItem item = new() { Header = header };
        item.Click += (_, _) => action();
        return item;
    }
}

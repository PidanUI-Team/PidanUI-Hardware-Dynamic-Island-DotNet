using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace DynamicIsland.Services;

/// <summary>
/// 控件触控行为：统一启用 WPF 的原生平移，让 ScrollViewer 支持手指和触控笔拖动。
/// 仅设置控件能力，不拦截点击、文本编辑或控件自身的交互。
/// </summary>
public static class TouchService
{
    public static readonly DependencyProperty EnableTouchScrollingProperty =
        DependencyProperty.RegisterAttached(
            "EnableTouchScrolling",
            typeof(bool),
            typeof(TouchService),
            new PropertyMetadata(false, OnEnableTouchScrollingChanged));

    public static void SetEnableTouchScrolling(DependencyObject element, bool value)
        => element.SetValue(EnableTouchScrollingProperty, value);

    public static bool GetEnableTouchScrolling(DependencyObject element)
        => (bool)element.GetValue(EnableTouchScrollingProperty);

    private static void OnEnableTouchScrollingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ScrollViewer viewer)
        {
            return;
        }

        bool enabled = (bool)e.NewValue;
        // 垂直拖动由 ScrollViewer 原生平移并负责边界/惯性；横向仍交给内容或外层处理。
        // 只设置 PanningMode，不再同时开启 IsManipulationEnabled：
        // 后者会让 ScrollViewer 参与 Manipulation 路由，触屏下可能抢走子级输入框的光标定位与文本选择。
        viewer.PanningMode = enabled ? PanningMode.VerticalOnly : PanningMode.None;
    }
}

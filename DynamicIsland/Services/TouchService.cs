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
        // 垂直拖动由 ScrollViewer 平移并负责边界/惯性；横向仍交给内容或外层处理。
        viewer.PanningMode = enabled ? PanningMode.VerticalOnly : PanningMode.None;
        // 允许 WPF Manipulation 事件参与，兼容未暴露 PanningMode 的模板/自定义控件。
        viewer.IsManipulationEnabled = enabled;
    }
}

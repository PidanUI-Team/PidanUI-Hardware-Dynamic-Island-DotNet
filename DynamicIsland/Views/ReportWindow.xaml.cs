using System.Windows;
using System.Windows.Threading;
using DynamicIsland.ViewModels;

namespace DynamicIsland.Views;

/// <summary>标准非模态报告对话框；显示后 1.8 秒取消临时置顶。</summary>
public sealed partial class ReportWindow : Window
{
    private readonly DispatcherTimer _topmostTimer;

    public ReportWindow(ReportViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        viewModel.CloseRequested += Close;
        _topmostTimer = new DispatcherTimer(TimeSpan.FromSeconds(1.8), DispatcherPriority.Normal, OnTopmostTick, Dispatcher);
        Closed += (_, _) => _topmostTimer.Stop();
    }

    public void BeginTopmost()
    {
        Topmost = true;
        _topmostTimer.Stop();
        _topmostTimer.Start();
    }

    private void OnTopmostTick(object? sender, EventArgs e)
    {
        _topmostTimer.Stop();
        Topmost = false;
    }
}

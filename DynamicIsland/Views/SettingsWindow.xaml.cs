using System.Windows;
using DynamicIsland.ViewModels;

namespace DynamicIsland.Views;

/// <summary>标准模态设置对话框：标题栏/边框由系统绘制，不做抠色透明。</summary>
public partial class SettingsWindow : Window
{
    public SettingsWindow(SettingsViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        viewModel.CloseRequested += Close;
        // 关窗即取消仍在跑的检查/下载请求：否则最坏要空耗几十秒才自然超时，用户也关不掉。
        Closed += (_, _) => viewModel.CancelPendingOperations();
    }
}

using System.Diagnostics;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DynamicIsland.Models;

namespace DynamicIsland.ViewModels;

/// <summary>错误报告文本与复制/反馈/关闭命令。</summary>
public sealed partial class ReportViewModel : ObservableObject
{
    [ObservableProperty] private string reportText = string.Empty;
    [ObservableProperty] private string statusText = string.Empty;

    public event Action? CloseRequested;

    [RelayCommand]
    private void Copy()
    {
        try
        {
            Clipboard.SetText(ReportText);
            StatusText = "已复制到剪贴板";
        }
        catch
        {
            StatusText = "复制失败，请手动选择文本";
        }
    }

    [RelayCommand]
    private void OpenSite()
    {
        try
        {
            Process.Start(new ProcessStartInfo(AppConstants.FeedbackUrl) { UseShellExecute = true });
        }
        catch
        {
            StatusText = "无法打开反馈网站";
        }
    }

    [RelayCommand]
    private void Close() => CloseRequested?.Invoke();
}

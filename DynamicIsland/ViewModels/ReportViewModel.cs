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

    /// <summary>
    /// 辅助方法：打开链接
    /// </summary>
    /// <param name="link">URL 链接</param>
    /// <param name="fallbackText">链接打开失败时提示</param>
    private void OpenLink(string link, string fallbackText = "无法打开链接")
    {
        try
        {
            Process.Start(new ProcessStartInfo(link) { UseShellExecute = true });
        }
        catch
        {
            StatusText = fallbackText;
        }
    }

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
    private void OpenSite() => OpenLink(AppConstants.FeedbackUrl, "无法打开反馈网站");

    [RelayCommand]
    private void OpenIssue() => OpenLink(AppConstants.FeedbackIssueUrl, "无法打开 GitHub Issue 页面");

    [RelayCommand]
    private void OpenEmail() => OpenLink(AppConstants.BuildFeedbackMailto(ReportText), "无法打开邮件客户端");

    [RelayCommand]
    private void Close() => CloseRequested?.Invoke();
}

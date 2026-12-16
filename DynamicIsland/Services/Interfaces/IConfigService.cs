using MonitorModule.Models;

namespace DynamicIsland.Services.Interfaces;

/// <summary>设置配置服务：兼容旧 JSON 并保留未知键，全部写入本地文件。</summary>
public interface IConfigService
{
    string Theme { get; }
    bool Photos { get; }
    int PhotoInterval { get; }
    bool PhotoAutoRotation { get; }
    bool PhotoRandom { get; }
    int RefreshInterval { get; }
    bool Topmost { get; }

    /// <summary>遇到无法恢复的错误时是否直接重启，不再询问用户；默认关闭。</summary>
    bool SilentRestart { get; }

    /// <summary>当前显示占用率的 GPU 索引；-1 表示在全部 GPU 中取最大值（默认口径）。</summary>
    int SelectedGpuIndex { get; }
    string ConfigPath { get; }

    /// <summary>当前启用的监控项集合；未配置项默认启用。</summary>
    IReadOnlySet<MetricKind> EnabledMetrics { get; }

    bool IsMetricEnabled(MetricKind kind);
    event EventHandler? Changed;
    void SetTheme(string theme);
    void SetPhotos(bool enabled);
    void SetPhotoInterval(int seconds);
    void SetPhotoAutoRotation(bool enabled);
    void SetPhotoRandom(bool enabled);
    void SetRefreshInterval(int seconds);
    void SetTopmost(bool enabled);
    void SetSilentRestart(bool enabled);
    void SetSelectedGpuIndex(int index);
    void SetMetricEnabled(MetricKind kind, bool enabled);
}

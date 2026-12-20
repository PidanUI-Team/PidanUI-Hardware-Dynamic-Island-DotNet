using DynamicIsland.Models;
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

    /// <summary>更新源偏好：自动（GitHub 优先、失败回退 AtomGit）/ 仅 GitHub / 仅 AtomGit；缺省自动。</summary>
    UpdateSourcePreference UpdateSource { get; }

    /// <summary>启动时自动检查并静默安装更新；默认关闭，避免未经用户同意替换正在运行的程序。</summary>
    bool AutoUpdate { get; }

    /// <summary>灵动岛整体大小倍率（1 / 1.25 / 1.5）；缺省 1x，非法值回落到 1x。</summary>
    double IslandScale { get; }

    /// <summary>当前显示占用率的 GPU 索引；-1 表示在全部 GPU 中取最大值（默认口径）。</summary>
    int SelectedGpuIndex { get; }
    string ConfigPath { get; }

    /// <summary>当前启用的监控项集合；未配置项默认启用。</summary>
    IReadOnlySet<MetricKind> EnabledMetrics { get; }

    bool IsMetricEnabled(MetricKind kind);

    /// <summary>读取配置里显式保存的监控项开关；配置没写过该项时为 null（用于区分默认值与用户显式关闭）。</summary>
    bool? GetMetricSetting(MetricKind kind);

    /// <summary>
    /// 配置结构版本：来自更新版本（高于当前）时保留全部未知键、不回写版本，
    /// 使降级到旧版程序后配置仍可安全读取。
    /// </summary>
    int ConfigSchemaVersion { get; }

    /// <summary>升级前把当前 config.json 复制为带版本号的备份，返回备份路径；失败返回 null。</summary>
    string? BackupForUpgrade();

    event EventHandler? Changed;
    void SetTheme(string theme);
    void SetPhotos(bool enabled);
    void SetPhotoInterval(int seconds);
    void SetPhotoAutoRotation(bool enabled);
    void SetPhotoRandom(bool enabled);
    void SetRefreshInterval(int seconds);
    void SetTopmost(bool enabled);
    void SetSilentRestart(bool enabled);
    void SetUpdateSource(UpdateSourcePreference source);
    void SetAutoUpdate(bool enabled);
    void SetIslandScale(double scale);
    void SetSelectedGpuIndex(int index);
    void SetMetricEnabled(MetricKind kind, bool enabled);
}

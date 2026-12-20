using DynamicIsland.Models;

namespace DynamicIsland.Services.Interfaces;

/// <summary>
/// 在线更新：检查最新版本、把安装包下载到本地临时目录，并按安装器既定参数拉起静默安装。
/// 默认先查 GitHub、失败自动回退 AtomGit；也可只走用户指定的源。
/// </summary>
public interface IUpdateService
{
    /// <summary>
    /// 检查是否有比当前版本更新的正式版；Error 非空表示所选链路全部失败。
    /// Auto 为 GitHub 优先 + AtomGit 回退，指定 GitHub / AtomGit 时只查该源。
    /// </summary>
    Task<UpdateCheckResult> CheckAsync(
        UpdateSourcePreference preference = UpdateSourcePreference.Auto,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 把指定 release 的安装包下载到临时目录并计算 SHA256。
    /// 不执行安装、不替换任何现有文件；返回的 InstallerPath 由调用方决定如何处理。
    /// </summary>
    Task<UpdateDownloadResult> DownloadAsync(
        ReleaseInfo release,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 用静默参数启动安装包（覆盖安装，装完由安装器拉起新版本）。
    /// 只负责拉起进程；调用方必须在成功后自行退出，避免新旧进程同时占用单实例互斥体。
    /// </summary>
    void StartInstaller(string installerPath);

    /// <summary>下载目录的绝对路径，供界面打开定位。</summary>
    string DownloadDirectory { get; }
}

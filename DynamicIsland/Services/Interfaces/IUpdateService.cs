using DynamicIsland.Models;

namespace DynamicIsland.Services.Interfaces;

/// <summary>
/// 在线更新：检查最新版本并把安装包下载到本地临时目录，安装环节留给打包/用户侧。
/// 先查 GitHub，失败自动回退 AtomGit；两个源的字段差异由实现内部屏蔽。
/// </summary>
public interface IUpdateService
{
    /// <summary>检查是否有比当前版本更新的正式版；Error 非空表示两个源都失败。</summary>
    Task<UpdateCheckResult> CheckAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 把指定 release 的安装包下载到临时目录并计算 SHA256。
    /// 不执行安装、不替换任何现有文件；返回的 InstallerPath 由调用方决定如何处理。
    /// </summary>
    Task<UpdateDownloadResult> DownloadAsync(
        ReleaseInfo release,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default);

    /// <summary>下载目录的绝对路径，供界面打开定位。</summary>
    string DownloadDirectory { get; }
}

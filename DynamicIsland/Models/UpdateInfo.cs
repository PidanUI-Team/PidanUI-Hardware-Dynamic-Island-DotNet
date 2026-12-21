namespace DynamicIsland.Models;

// ==== 在线更新数据模型 ====
// 把 GitHub / AtomGit 两边字段不同的响应归一到同一组类型，上层只认这里的模型。

/// <summary>一次发布中的一个可下载附件。</summary>
/// <param name="Digest">GitHub 提供的 sha256 摘要，形如 sha256:xxx；AtomGit 无此字段。</param>
public sealed record ReleaseAsset(
    string Name,
    string DownloadUrl,
    long? Size,
    string? Digest);

/// <summary>统一后的发布信息，屏蔽两个更新源的字段差异。</summary>
public sealed record ReleaseInfo(
    string TagName,
    string Name,
    string Body,
    bool Prerelease,
    DateTimeOffset? PublishedAt,
    IReadOnlyList<ReleaseAsset> Assets);

/// <summary>本次更新检查实际命中的源。</summary>
public enum UpdateSource
{
    GitHub,
    AtomGit,
}

/// <summary>
/// 用户选择的更新源偏好。Auto 保留「GitHub 优先、失败回退 AtomGit」的默认链路，
/// 另外两档只在用户明确指定时使用，用于绕开被限流或不可达的源。
/// </summary>
public enum UpdateSourcePreference
{
    Auto,
    GitHub,
    AtomGit,
}

/// <summary>版本检查结果；Error 非空时其余字段可能为空。</summary>
public sealed record UpdateCheckResult(
    bool HasUpdate,
    Version? LatestVersion,
    ReleaseInfo? Release,
    UpdateSource Source,
    string? Error);

/// <summary>
/// 下载结果。ChecksumVerified 为 true 表示校验和存在且通过；
/// 发布未提供校验和时为 false，但下载本身成功，由界面据 ChecksumNote 提示。
/// </summary>
public sealed record UpdateDownloadResult(
    bool Success,
    string? InstallerPath,
    string ChecksumNote,
    bool ChecksumVerified,
    string? Error);

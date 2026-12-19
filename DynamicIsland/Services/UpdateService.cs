using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using DynamicIsland.Models;
using DynamicIsland.Services.Interfaces;

namespace DynamicIsland.Services;

/// <summary>
/// 在线更新服务：GitHub latest 为主源，失败自动回退 AtomGit 镜像。
/// 两个源的响应字段不一致（AtomGit 的 tag/prerelease/assets 可空），统一在解析层归一。
/// 只负责检查与下载到临时目录，安装环节留给打包侧和用户手动触发。
/// </summary>
public sealed class UpdateService : IUpdateService
{
    // 静态单例复用连接，避免每次检查都新建 HttpClient 造成 socket 耗尽。
    private static readonly HttpClient Http = CreateClient();
    private readonly ILogService _log;

    public UpdateService(ILogService log) => _log = log;

    public string DownloadDirectory { get; } =
        Path.Combine(Path.GetTempPath(), "PidanUI-DynamicIsland-Updates");

    private static HttpClient CreateClient()
    {
        HttpClient client = new() { Timeout = TimeSpan.FromSeconds(AppConstants.UpdateTimeoutSeconds) };
        // GitHub 要求 User-Agent，缺失会返回 403；AtomGit 不强制但带上无害。
        client.DefaultRequestHeaders.UserAgent.ParseAdd(AppConstants.UpdateUserAgent);
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return client;
    }

    public async Task<UpdateCheckResult> CheckAsync(CancellationToken cancellationToken = default)
    {
        (ReleaseInfo? release, UpdateSource source, string? error) =
            await FetchLatestAsync(AppConstants.GitHubLatestReleaseUrl, UpdateSource.GitHub, cancellationToken);

        // 主源失败不直接判失败：GitHub 超时/限流时 AtomGit 镜像通常仍可用。
        if (release is null)
        {
            (release, source, error) = await FetchLatestAsync(
                AppConstants.AtomGitLatestReleaseUrl, UpdateSource.AtomGit, cancellationToken);
        }

        if (release is null)
        {
            return new UpdateCheckResult(false, null, null, source, error ?? "未获取到版本信息");
        }

        // 预发布不参与自动更新提示，避免把 rc 当成正式版推送。
        if (release.Prerelease)
        {
            return new UpdateCheckResult(false, null, release, source, null);
        }

        Version? current = ParseVersion(AppConstants.ProgramVersion);
        Version? latest = ParseVersion(release.TagName);
        bool hasUpdate = current is not null && latest is not null && latest > current;
        _log.Info($"更新检查：源={source}，最新={release.TagName}，当前={AppConstants.ProgramVersion}，有更新={hasUpdate}");
        return new UpdateCheckResult(hasUpdate, latest, release, source, null);
    }

    public async Task<UpdateDownloadResult> DownloadAsync(
        ReleaseInfo release,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ReleaseAsset? installer = PickInstaller(release.Assets);
        if (installer is null)
        {
            return new UpdateDownloadResult(false, null, string.Empty, false, "发布中没有找到安装包附件（exe/msi）");
        }

        try
        {
            Directory.CreateDirectory(DownloadDirectory);
            // 只取文件名，忽略 release 附件的目录部分，避免拼出下载目录之外的路径。
            string target = Path.Combine(DownloadDirectory, Path.GetFileName(installer.Name));
            using HttpResponseMessage response = await Http.GetAsync(
                installer.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();

            long? total = response.Content.Headers.ContentLength;
            await using Stream remote = await response.Content.ReadAsStreamAsync(cancellationToken);
            await using FileStream file = new(target, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);

            byte[] buffer = new byte[81920];
            long written = 0;
            int read;
            while ((read = await remote.ReadAsync(buffer, cancellationToken)) > 0)
            {
                await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                written += read;
                if (total is > 0)
                {
                    progress?.Report((int)(written * 100 / total.Value));
                }
            }

            await file.FlushAsync(cancellationToken);
            string sha = await ComputeSha256Async(target, cancellationToken);

            // GitHub 的 assets 带 digest（sha256:xxx），AtomGit 文档无此字段。
            // 有校验值则比对，没有则只记录实际值供人工核对，不阻断下载。
            bool verified = false;
            string note;
            if (!string.IsNullOrWhiteSpace(installer.Digest)
                && installer.Digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            {
                string expected = installer.Digest["sha256:".Length..].Trim();
                verified = string.Equals(expected, sha, StringComparison.OrdinalIgnoreCase);
                note = verified
                    ? $"SHA256 校验通过（{ShortHash(sha)}…）"
                    : $"SHA256 校验失败：期望 {expected}，实际 {sha}";
            }
            else
            {
                note = $"源未提供校验值，实际 SHA256：{sha}";
            }

            progress?.Report(100);
            _log.Info($"更新包下载完成：{target}；{note}");
            return new UpdateDownloadResult(true, target, note, verified, null);
        }
        catch (Exception ex)
        {
            _log.Error("下载更新包失败", ex);
            return new UpdateDownloadResult(false, null, string.Empty, false, ex.Message);
        }
    }

    private async Task<(ReleaseInfo? Release, UpdateSource Source, string? Error)> FetchLatestAsync(
        string url, UpdateSource source, CancellationToken cancellationToken)
    {
        try
        {
            using HttpResponseMessage response = await Http.GetAsync(url, cancellationToken);
            response.EnsureSuccessStatusCode();
            string json = await response.Content.ReadAsStringAsync(cancellationToken);
            using JsonDocument doc = JsonDocument.Parse(json);
            ReleaseInfo? release = ParseRelease(doc.RootElement);
            return release is null
                ? (null, source, "响应中没有可解析的 release")
                : (release, source, null);
        }
        catch (Exception ex)
        {
            _log.Warn($"更新源 {source} 请求失败：{ex.Message}");
            return (null, source, $"{source}：{ex.Message}");
        }
    }

    // ==== 响应解析 ====
    private static ReleaseInfo? ParseRelease(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        string? tag = GetString(root, "tag_name");
        if (string.IsNullOrWhiteSpace(tag))
        {
            return null;
        }

        List<ReleaseAsset> assets = [];
        if (root.TryGetProperty("assets", out JsonElement assetsElement)
            && assetsElement.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement asset in assetsElement.EnumerateArray())
            {
                string? name = GetString(asset, "name");
                string? url = GetString(asset, "browser_download_url");
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(url))
                {
                    continue;
                }

                assets.Add(new ReleaseAsset(name, url, GetInt64(asset, "size"), GetString(asset, "digest")));
            }
        }

        // GitHub 用 published_at，AtomGit 用 created_at；两者都读，取先命中的。
        string? created = GetString(root, "published_at") ?? GetString(root, "created_at");
        DateTimeOffset? published = DateTimeOffset.TryParse(
            created, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset parsed)
            ? parsed
            : null;

        return new ReleaseInfo(
            tag,
            GetString(root, "name") ?? tag,
            GetString(root, "body") ?? string.Empty,
            GetBool(root, "prerelease") ?? false,
            published,
            assets);
    }

    private static string? GetString(JsonElement element, string name)
        => element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static bool? GetBool(JsonElement element, string name)
        => element.TryGetProperty(name, out JsonElement value)
           && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : null;

    private static long? GetInt64(JsonElement element, string name)
        => element.TryGetProperty(name, out JsonElement value)
           && value.ValueKind == JsonValueKind.Number
           && value.TryGetInt64(out long number)
            ? number
            : null;

    // ==== 版本号与附件 ====
    private static Version? ParseVersion(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
        {
            return null;
        }

        string text = tag.Trim().TrimStart('v', 'V');
        // 只取「数字与点」组成的版本主体，忽略 -rc1 / +build 等后缀。
        int end = 0;
        while (end < text.Length && (char.IsDigit(text[end]) || text[end] == '.'))
        {
            end++;
        }

        return Version.TryParse(text[..end], out Version? version) ? version : null;
    }

    private static ReleaseAsset? PickInstaller(IReadOnlyList<ReleaseAsset> assets)
        => assets
            .Where(a => a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(a => a.Name.Contains("installer", StringComparison.OrdinalIgnoreCase))
            .FirstOrDefault()
           ?? assets.FirstOrDefault(a => a.Name.EndsWith(".msi", StringComparison.OrdinalIgnoreCase));

    private static async Task<string> ComputeSha256Async(string path, CancellationToken cancellationToken)
    {
        await using FileStream stream = File.OpenRead(path);
        byte[] hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static string ShortHash(string sha) => sha.Length <= 12 ? sha : sha[..12];
}

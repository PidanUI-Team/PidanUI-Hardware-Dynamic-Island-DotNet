using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using DynamicIsland.Models;
using DynamicIsland.Services.Interfaces;

namespace DynamicIsland.Services;

/// <summary>
/// 在线更新服务：默认 GitHub latest 为主源、失败回退 AtomGit 镜像，也可只走用户指定的单一源。
/// 两个源的响应字段不一致（AtomGit 的 tag/prerelease/assets 可空），统一在解析层归一。
/// 负责检查、下载到临时目录，以及按安装器既定参数拉起静默安装；退出与重启时机由调用方决定。
/// </summary>
public sealed class UpdateService : IUpdateService
{
    // 静态单例复用连接，避免每次检查都新建 HttpClient 造成 socket 耗尽。
    private static readonly HttpClient Http = CreateClient();

    // 域名可达性缓存：解析失败的 host 在窗口期内直接跳过，避免每次检查都抛一次
    // "不知道这样的主机"（HttpRequestException）——这是调试器输出窗口里反复出现的那类异常。
    private static readonly ConcurrentDictionary<string, DateTimeOffset> DnsFailures = new();
    private static readonly TimeSpan DnsFailureTtl = TimeSpan.FromMinutes(10);

    // 下载写的是同一个临时文件；自动更新与手动下载并发时必须排队，否则后到者会撞上 FileShare.None。
    private static readonly SemaphoreSlim DownloadGate = new(1, 1);

    // 上次成功的检查链接：优先复用命中的源，减少 successive 检查对失败镜像的重复尝试。
    private static string? _lastGoodCheckUrl;
    // 上次成功的下载链接：下载候选同样优先命中它，避免每次都从已失效的镜像开始。
    private static string? _lastGoodDownloadUrl;
    private readonly ILogService _log;

    public UpdateService(ILogService log) => _log = log;

    public string DownloadDirectory { get; } =
        Path.Combine(Path.GetTempPath(), "PidanUI-DynamicIsland-Updates");

    private static HttpClient CreateClient()
    {
        // 超时不放在 HttpClient 上：检查与下载差异巨大（元数据秒级、安装包经镜像可能几十秒），
        // 统一用一个全局值会要么让慢镜像必超时、要么让检查失败回退迟钝。改由各操作用自己的 CTS 控制。
        HttpClient client = new() { Timeout = Timeout.InfiniteTimeSpan };
        // GitHub 要求 User-Agent，缺失会返回 403；AtomGit 不强制但带上无害。
        client.DefaultRequestHeaders.UserAgent.ParseAdd(AppConstants.UpdateUserAgent);
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return client;
    }

    public async Task<UpdateCheckResult> CheckAsync(
        UpdateSourcePreference preference = UpdateSourcePreference.Auto,
        CancellationToken cancellationToken = default)
    {
        string? githubError = null;
        if (preference is UpdateSourcePreference.Auto or UpdateSourcePreference.GitHub)
        {
            // GitHub 主源同样走代理：v4 → v6 → 原始直链，任一命中即停。
            // 上次成功的源提到队首，且先按 DNS 可达性过滤，避免对本机解析不了的镜像（如 v6）
            // 发起注定失败的 HTTP 请求——那正是调试器里 HttpRequestException / TaskCanceledException 的来源。
            IReadOnlyList<string> candidates = PreferLastGood(
                BuildUrlCandidates(AppConstants.GitHubLatestReleaseUrl), _lastGoodCheckUrl);
            (ReleaseInfo? release, UpdateSource source, string? error) =
                await FetchFirstSuccessAsync(candidates, UpdateSource.GitHub, cancellationToken)
                    .ConfigureAwait(false);
            if (release is not null)
            {
                return BuildCheckResult(release, source);
            }

            githubError = error;
            // 用户指定只走 GitHub 时不再回退：否则「选了 GitHub 却拿到 AtomGit 的包」会让人误判链路。
            if (preference == UpdateSourcePreference.GitHub)
            {
                return new UpdateCheckResult(
                    false, null, null, UpdateSource.GitHub, githubError ?? "未获取到版本信息");
            }
        }

        // 自动链路：主源失败不直接判失败，GitHub 超时/限流时 AtomGit 镜像通常仍可用。
        (ReleaseInfo? fallback, UpdateSource fallbackSource, string? fallbackError) =
            await FetchLatestAsync(AppConstants.AtomGitLatestReleaseUrl, UpdateSource.AtomGit, cancellationToken)
                .ConfigureAwait(false);
        if (fallback is null)
        {
            // 自动链路把两个源的原因都带上，便于用户判断是限流还是镜像也不可用。
            string reason = githubError is null
                ? fallbackError ?? "未获取到版本信息"
                : $"{githubError}；{fallbackError ?? "AtomGit 未获取到版本信息"}";
            return new UpdateCheckResult(false, null, null, UpdateSource.AtomGit, reason);
        }

        return BuildCheckResult(fallback, fallbackSource);
    }

    public void StartInstaller(string installerPath)
    {
        if (string.IsNullOrWhiteSpace(installerPath) || !File.Exists(installerPath))
        {
            throw new FileNotFoundException("安装包不存在，无法启动更新", installerPath);
        }

        // 静默参数是 Inno Setup 专用；msi 走同一串参数只会失败并留下未完成的升级，明确拒绝。
        if (!installerPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("当前只支持 exe 安装包，msi 请手动安装");
        }

        // 参数与安装脚本注释一致：静默覆盖安装并关闭占用文件的旧进程；
        // 不传 /NORESTARTAPPLICATIONS，安装器装完会自行拉起新版本。
        Process.Start(new ProcessStartInfo(installerPath)
        {
            UseShellExecute = true,
            Arguments = AppConstants.InstallerSilentArguments,
            WorkingDirectory = Path.GetDirectoryName(installerPath) ?? DownloadDirectory,
        });
        _log.Info($"已启动静默安装：{installerPath}");
    }

    /// <summary>把命中的 release 归一成检查结果：预发布不提示更新，版本号解析失败按无更新处理。</summary>
    private UpdateCheckResult BuildCheckResult(ReleaseInfo release, UpdateSource source)
    {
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
        // 启动自动更新与设置页手动下载可能同时发生：两者写同一个目标文件，
        // 并发会互相抢句柄（FileShare.None）并把对方判成源故障。串行化后后来的那次直接复用/覆盖同一个包。
        await DownloadGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await DownloadCoreAsync(release, progress, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            DownloadGate.Release();
        }
    }

    private async Task<UpdateDownloadResult> DownloadCoreAsync(
        ReleaseInfo release,
        IProgress<int>? progress,
        CancellationToken cancellationToken)
    {
        ReleaseAsset? installer = PickInstaller(release.Assets);
        if (installer is null)
        {
            return new UpdateDownloadResult(false, null, string.Empty, false, "发布中没有找到安装包附件（exe/msi）");
        }

        // 期望的 SHA256 在换源前解析一次：GitHub 附件自带 digest，AtomGit 没有，
        // 回退读发布里的 manifest.json（流水线写入 installer/sha256），否则镜像源永远拿不到可校验的包。
        string? expectedSha = await ResolveExpectedShaAsync(release, installer, cancellationToken).ConfigureAwait(false);

        // 下载候选按优先级排列：GitHub 源先走 v4 镜像，再 v6 镜像，最后回退原始直链；
        // 非 GitHub 源（AtomGit）本就是国内可达节点，只有一个原始链接。
        // 与检查路径一致：上次成功的源提到队首，且先按域名可达性过滤 ——
        // 否则域名能解析但连接被黑洞的镜像会把每个候选拖满 180 秒，最坏 6 分钟才回落直链。
        IReadOnlyList<string> candidates = PreferLastGood(
            BuildUrlCandidates(installer.DownloadUrl), _lastGoodDownloadUrl ?? _lastGoodCheckUrl);
        // 换源时新候选从 0 重新上报会让进度条倒退，看起来像下载重启；用单调包装吃掉回跳。
        IProgress<int>? monotonic = progress is null ? null : new MonotonicProgress(progress);
        Exception? lastError = null;
        foreach (string url in candidates)
        {
            // 解析不了（或刚被判定连不通）的镜像直接跳过，不发请求、不等超时。
            if (!await IsHostReachableAsync(url, cancellationToken).ConfigureAwait(false))
            {
                _log.Warn($"下载源 {url} 域名不可达，跳过");
                lastError ??= new HttpRequestException($"域名无法解析：{url}");
                continue;
            }

            try
            {
                UpdateDownloadResult result = await DownloadFromAsync(url, installer, expectedSha, monotonic, cancellationToken);
                Volatile.Write(ref _lastGoodDownloadUrl, url);
                return result;
            }
            catch (Exception ex)
            {
                // 用户主动取消时不继续尝试其余源，直接交回上层。
                if (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                lastError = ex;
                MarkHostUnreachable(url, ex);
                _log.Warn($"下载源 {url} 失败：{ex.Message}；尝试下一个候选");
            }
        }

        _log.Error("下载更新包失败：所有候选源均不可用", lastError);
        return new UpdateDownloadResult(false, null, string.Empty, false, lastError?.Message ?? "所有下载源均失败");
    }

    /// <summary>
    /// 从原始链接（检查 API 或下载直链）构造带优先级的候选：GitHub 链接先走 v4 镜像，再 v6 镜像，
    /// 最后回退原始直链；AtomGit 等非 GitHub 链接保持原样。检查与下载共用同一套优先级。
    /// </summary>
    private static IReadOnlyList<string> BuildUrlCandidates(string originalUrl)
        => IsGitHubUrl(originalUrl)
            ? [AppConstants.GitHubProxyPrefixV4 + originalUrl, AppConstants.GitHubProxyPrefixV6 + originalUrl, originalUrl]
            : [originalUrl];

    /// <summary>判断链接是否指向 GitHub（检查用的 api.github.com，或下载用的 github.com / releases CDN）。</summary>
    private static bool IsGitHubUrl(string url)
        => Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
           && (uri.Host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase)
               || uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
               || uri.Host.Equals("objects.githubusercontent.com", StringComparison.OrdinalIgnoreCase));

    /// <summary>把上次成功的链接提到候选队首，命中后可直接复用，减少重复踩失败镜像。</summary>
    private static IReadOnlyList<string> PreferLastGood(IReadOnlyList<string> candidates, string? lastGood)
    {
        if (lastGood is null || !candidates.Contains(lastGood, StringComparer.Ordinal))
        {
            return candidates;
        }
        List<string> reordered = [lastGood];
        reordered.AddRange(candidates.Where(u => !string.Equals(u, lastGood, StringComparison.Ordinal)));
        return reordered;
    }

    /// <summary>
    /// 解析本次下载期望的 SHA256：优先用附件自带的 digest（GitHub），缺失时读发布里的 manifest.json
    /// （流水线写入 installer/sha256）。拿不到返回 null，调用方按「源未提供校验值」处理。
    /// AtomGit 不返回 digest，没有这条回退时自动更新永远拿不到可校验的包。
    /// </summary>
    private async Task<string?> ResolveExpectedShaAsync(
        ReleaseInfo release,
        ReleaseAsset installer,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(installer.Digest)
            && installer.Digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
        {
            return installer.Digest["sha256:".Length..].Trim().ToLowerInvariant();
        }

        ReleaseAsset? manifest = release.Assets.FirstOrDefault(a =>
            string.Equals(a.Name, "manifest.json", StringComparison.OrdinalIgnoreCase));
        if (manifest is null)
        {
            return null;
        }

        try
        {
            string? json = await FetchTextFirstSuccessAsync(manifest.DownloadUrl, cancellationToken).ConfigureAwait(false);
            if (json is null)
            {
                return null;
            }

            using JsonDocument doc = JsonDocument.Parse(json);
            string? sha = GetString(doc.RootElement, "sha256");
            if (string.IsNullOrWhiteSpace(sha))
            {
                return null;
            }

            // 清单记录的是它自己那一版的安装包名：名字不符说明镜像把不同版本的清单和包混在一起了。
            string? fileName = GetString(doc.RootElement, "installer");
            if (!string.IsNullOrWhiteSpace(fileName)
                && !string.Equals(fileName, installer.Name, StringComparison.OrdinalIgnoreCase))
            {
                _log.Warn($"校验清单与安装包不匹配（{fileName} ≠ {installer.Name}），忽略清单校验值");
                return null;
            }

            return sha.Trim().ToLowerInvariant();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // 清单读不到不影响下载本身，只是缺少校验值；自动更新会因此跳过安装。
            _log.Warn($"读取校验清单失败：{ex.Message}");
            return null;
        }
    }

    /// <summary>按候选顺序取第一个能读到的文本资源（目前只用于 manifest.json）。</summary>
    private async Task<string?> FetchTextFirstSuccessAsync(string url, CancellationToken cancellationToken)
    {
        foreach (string candidate in PreferLastGood(BuildUrlCandidates(url), _lastGoodDownloadUrl))
        {
            if (!await IsHostReachableAsync(candidate, cancellationToken).ConfigureAwait(false))
            {
                continue;
            }

            try
            {
                using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(AppConstants.UpdateCheckTimeoutSeconds));
                using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(
                    cancellationToken, timeout.Token);
                using HttpResponseMessage response = await Http.GetAsync(candidate, linked.Token).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                return await response.Content.ReadAsStringAsync(linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _log.Warn($"读取 {candidate} 失败：{ex.Message}");
            }
        }

        return null;
    }

    /// <summary>
    /// 连接类失败（解析不到、握手失败、连接被重置）写入不可达缓存，
    /// 让同一 host 在 TTL 内被后续检查/下载直接跳过。纯粹的超时与哈希不符不写入。
    /// </summary>
    private static void MarkHostUnreachable(string url, Exception error)
    {
        if (error is not (HttpRequestException or SocketException))
        {
            return;
        }

        if (Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
        {
            DnsFailures[uri.Host] = DateTimeOffset.UtcNow;
        }
    }

    /// <summary>
    /// 解析 host 并缓存失败结果：解析不了（或已被 <see cref="MarkHostUnreachable"/> 标记为连不通）的域名
    /// 在 TTL 内直接判不可达，不再发请求。这样调试器不会为 v6 这类本机无法解析的镜像反复抛
    /// HttpRequestException；成功一次即清除缓存。用异步 DNS 查询，避免在 UI 线程上阻塞。
    /// </summary>
    private static async Task<bool> IsHostReachableAsync(string url, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
        {
            return false;
        }
        string host = uri.Host;
        // 已是 IP 地址，无需解析。
        if (IPAddress.TryParse(host, out _))
        {
            return true;
        }
        if (DnsFailures.TryGetValue(host, out DateTimeOffset failedAt))
        {
            if (DateTimeOffset.UtcNow - failedAt < DnsFailureTtl)
            {
                return false;
            }
            DnsFailures.TryRemove(host, out _);
        }
        try
        {
            _ = await Dns.GetHostAddressesAsync(host, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (SocketException)
        {
            DnsFailures[host] = DateTimeOffset.UtcNow;
            return false;
        }
    }

    /// <summary>按候选顺序请求检查接口，第一个拿到可解析 release 的即返回，全失败才回退下一源。</summary>
    private async Task<(ReleaseInfo? Release, UpdateSource Source, string? Error)> FetchFirstSuccessAsync(
        IReadOnlyList<string> urls, UpdateSource source, CancellationToken cancellationToken)
    {
        string? lastError = null;
        foreach (string url in urls)
        {
            (ReleaseInfo? release, _, string? error) = await FetchLatestAsync(url, source, cancellationToken);
            if (release is not null)
            {
                Volatile.Write(ref _lastGoodCheckUrl, url);
                return (release, source, null);
            }
            lastError = error;
        }
        return (null, source, lastError);
    }

    private async Task<UpdateDownloadResult> DownloadFromAsync(
        string url,
        ReleaseAsset installer,
        string? expectedSha,
        IProgress<int>? progress,
        CancellationToken cancellationToken)
    {
        // 下载按单个候选独立计时：镜像慢但可用时给足预算（180 秒总上限）。
        using CancellationTokenSource downloadTimeout = new(TimeSpan.FromSeconds(AppConstants.UpdateDownloadTimeoutSeconds));
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken, downloadTimeout.Token);
        // 无数据容忍：连接/读取每有一次进展就续期，连续 20 秒没有任何字节即判定该源卡死并换源。
        // 这样「域名能解析但连接黑洞」的镜像不会被拖满 180 秒，而慢速但仍在传输的镜像不会被误杀。
        using CancellationTokenSource stall = CancellationTokenSource.CreateLinkedTokenSource(linked.Token);
        TimeSpan stallTimeout = TimeSpan.FromSeconds(AppConstants.UpdateDownloadStallTimeoutSeconds);
        stall.CancelAfter(stallTimeout);
        CancellationToken token = stall.Token;

        Directory.CreateDirectory(DownloadDirectory);
        // 只取文件名，忽略 release 附件的目录部分，避免拼出下载目录之外的路径。
        string target = Path.Combine(DownloadDirectory, Path.GetFileName(installer.Name));
        // 先写临时文件、成功后再原子替换为正式路径，中途失败不会留下被误认成完整安装包的半成品。
        string staging = target + ".download";
        try
        {
            using HttpResponseMessage response = await Http.GetAsync(
                url, HttpCompletionOption.ResponseHeadersRead, token);
            response.EnsureSuccessStatusCode();

            long? total = response.Content.Headers.ContentLength;
            await using Stream remote = await response.Content.ReadAsStreamAsync(token);
            string sha;
            // SHA256 边下载边算：旧实现对已用 FileShare.None 打开的文件再 OpenRead 算哈希，
            // 必然触发共享冲突 IOException；改为流式累加，全程只持有写句柄，不再二次打开。
            await using (FileStream file = new(staging, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
            using (IncrementalHash hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                byte[] buffer = new byte[81920];
                long written = 0;
                int read;
                while ((read = await remote.ReadAsync(buffer, token)) > 0)
                {
                    // 收到字节即续期：只有真正停下来才触发 20 秒判定。
                    stall.CancelAfter(stallTimeout);
                    await file.WriteAsync(buffer.AsMemory(0, read), token);
                    hasher.AppendData(buffer.AsSpan(0, read));
                    written += read;
                    if (total is > 0)
                    {
                        progress?.Report((int)(written * 100 / total.Value));
                    }
                }

                await file.FlushAsync(token);
                sha = Convert.ToHexString(hasher.GetHashAndReset()).ToLowerInvariant();
            } // 此处关闭写句柄，随后才能安全地移动/覆盖文件。

            // 期望值来自 GitHub 附件的 digest，缺失时来自发布里的 manifest.json。
            // 有校验值则必须比对：镜像投毒或传输损坏会在这里暴露，此时绝不能把包交给用户执行，
            // 直接删掉半成品并抛错，由上层换下一个候选源重试。
            bool verified = false;
            string note;
            if (!string.IsNullOrWhiteSpace(expectedSha))
            {
                verified = string.Equals(expectedSha, sha, StringComparison.OrdinalIgnoreCase);
                note = verified
                    ? $"SHA256 校验通过（{ShortHash(sha)}…）"
                    : $"SHA256 校验失败：期望 {expectedSha}，实际 {sha}";
                if (!verified)
                {
                    // 删掉 staging 后抛出，catch 里的 TryDeletePartial 会兜底；正式路径始终不被写入。
                    throw new InvalidDataException(note);
                }
            }
            else
            {
                note = $"源未提供校验值，实际 SHA256：{sha}";
            }

            // 写句柄已关闭，原子替换正式路径；目标若存在同名的旧半成品会被覆盖。
            File.Move(staging, target, overwrite: true);
            progress?.Report(100);
            _log.Info($"更新包下载完成：{target}；源={url}；{note}");
            return new UpdateDownloadResult(true, target, note, verified, null);
        }
        catch (OperationCanceledException) when (
            downloadTimeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            // 总预算耗尽：清掉半成品并换成明确文案，避免上层只能看到无信息的取消异常。
            TryDeletePartial(staging);
            throw new TimeoutException(
                $"下载源 {url} 超过 {AppConstants.UpdateDownloadTimeoutSeconds} 秒仍未完成，判定超时");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // 既不是用户取消、也不是总超时，只剩「无数据」这一条路径。
            TryDeletePartial(staging);
            throw new TimeoutException(
                $"下载源 {url} 连续 {AppConstants.UpdateDownloadStallTimeoutSeconds} 秒没有数据，判定该源卡死");
        }
        catch
        {
            // 超时或中断只清理临时文件，不碰正式路径，避免误删上一次Downloads里的完整包。
            TryDeletePartial(staging);
            throw;
        }
    }

    /// <summary>把逐候选的 0~100 进度折算成全局单调序列：换源时新候选从 0 上报也不会让进度条倒退。</summary>
    private sealed class MonotonicProgress(IProgress<int> inner) : IProgress<int>
    {
        private int _reported;

        public void Report(int value)
        {
            int previous = Volatile.Read(ref _reported);
            while (value > previous)
            {
                int observed = Interlocked.CompareExchange(ref _reported, value, previous);
                if (observed == previous)
                {
                    inner.Report(value);
                    return;
                }

                previous = observed;
            }
        }
    }

    private void TryDeletePartial(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex)
        {
            // 清理失败不能掩盖真正的下载异常，仅记录。
            _log.Warn($"清理半成品安装包失败（{path}）：{ex.Message}");
        }
    }

    private async Task<(ReleaseInfo? Release, UpdateSource Source, string? Error)> FetchLatestAsync(
        string url, UpdateSource source, CancellationToken cancellationToken)
    {
        try
        {
            // 域名解析不通就直接跳过，避免 GetAsync 抛 HttpRequestException（"不知道这样的主机"）
            // 和随之而来的长超时；失败结果缓存起来，短时间内不再重复解析。
            if (!await IsHostReachableAsync(url, cancellationToken).ConfigureAwait(false))
            {
                string reason = $"域名无法解析：{url}";
                _log.Warn($"更新源 {source} 跳过（{reason}）");
                return (null, source, $"{source}：{reason}");
            }

            // 检查只取元数据，15 秒足够；超时即视为该候选不可用，快速切下一个。
            using CancellationTokenSource checkTimeout = new(TimeSpan.FromSeconds(AppConstants.UpdateCheckTimeoutSeconds));
            using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken, checkTimeout.Token);
            using HttpResponseMessage response = await Http.GetAsync(url, linked.Token);
            response.EnsureSuccessStatusCode();
            string json = await response.Content.ReadAsStringAsync(linked.Token);
            using JsonDocument doc = JsonDocument.Parse(json);
            ReleaseInfo? release = ParseRelease(doc.RootElement);
            return release is null
                ? (null, source, "响应中没有可解析的 release")
                : (release, source, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // 用户取消（关设置窗）：向上传播，由上层显示"已取消"，不再当作源故障写日志。
            throw;
        }
        catch (OperationCanceledException)
        {
            // 只剩下 15 秒检查超时这一条路径，给出可读原因而不是裸的取消异常文案。
            string reason = $"超过 {AppConstants.UpdateCheckTimeoutSeconds} 秒未响应，已超时";
            _log.Warn($"更新源 {source} 请求超时（{url}）");
            return (null, source, $"{source}：{reason}");
        }
        catch (Exception ex)
        {
            _log.Warn($"更新源 {source} 请求失败（{url}）：{ex.Message}");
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

    private static string ShortHash(string sha) => sha.Length <= 12 ? sha : sha[..12];
}

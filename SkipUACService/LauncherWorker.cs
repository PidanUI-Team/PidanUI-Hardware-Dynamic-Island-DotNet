using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace SkipUACService;

/// <summary>监听本机命名管道，在当前控制台会话中以已登录用户令牌启动灵动岛。</summary>
internal sealed class LauncherWorker : BackgroundService
{
    private static readonly UTF8Encoding Utf8 = new(false);
    private readonly ILogger<LauncherWorker> _logger;

    public LauncherWorker(ILogger<LauncherWorker> logger) => _logger = logger;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        PipeSecurity security = new();
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
            PipeAccessRights.ReadWrite, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            PipeAccessRights.FullControl, AccessControlType.Allow));

        // 服务随机启动时主动拉起主程序；用户登录前没有活动会话，TryLaunch 会安全跳过。
        if (!InteractiveLauncher.TryLaunch(out string startupError)
            && _logger.IsEnabled(LogLevel.Information))
        {
            _logger.LogInformation("服务启动时未拉起灵动岛：{Error}", startupError);
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using NamedPipeServerStream pipe = NamedPipeServerStreamAcl.Create(
                    ServiceSettings.PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous, 4096, 4096, security);
                await pipe.WaitForConnectionAsync(stoppingToken);

                using StreamReader reader = new(pipe, Utf8, false, 1024, true);
                await using StreamWriter writer = new(pipe, Utf8, 1024, true);
                string? request = await reader.ReadLineAsync(stoppingToken);
                string response;
                if (request == "launch")
                {
                    response = InteractiveLauncher.TryLaunch(out string error) ? "ok" : $"error: {error}";
                    if (response != "ok" && _logger.IsEnabled(LogLevel.Warning))
                    {
                        _logger.LogWarning("启动灵动岛失败：{Error}", error);
                    }
                }
                else
                {
                    response = "error: unknown command";
                }
                await writer.WriteLineAsync(response);
                await writer.FlushAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                if (_logger.IsEnabled(LogLevel.Warning))
                {
                    _logger.LogWarning(ex, "命名管道监听失败，将重试");
                }
                try { await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken); }
                catch (OperationCanceledException) { break; }
            }
        }
    }
}

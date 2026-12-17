using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace SkipUACService;

/// <summary>Windows 服务入口。</summary>
internal static class Program
{
    public static async Task Main(string[] args)
    {
        HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);
        builder.Services.AddWindowsService(options => options.ServiceName = ServiceSettings.ServiceName);
        builder.Services.AddHostedService<LauncherWorker>();
        await builder.Build().RunAsync();
    }
}

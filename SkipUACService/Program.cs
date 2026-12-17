using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace SkipUACService;

/// <summary>Windows 服务入口；显式声明 Main，与其他项目的入口风格保持一致。</summary>
internal static class Program
{
    public static async Task Main(string[] args)
    {
        HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);
        builder.Services.AddWindowsService(options => options.ServiceName = "SkipUACService");
        builder.Services.AddHostedService<LauncherWorker>();
        await builder.Build().RunAsync();
    }
}

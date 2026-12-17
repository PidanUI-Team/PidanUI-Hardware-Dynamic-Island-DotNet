using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SkipUACService;

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);
builder.Services.AddWindowsService(options => options.ServiceName = "SkipUACService");
builder.Services.AddHostedService<LauncherWorker>();
await builder.Build().RunAsync();

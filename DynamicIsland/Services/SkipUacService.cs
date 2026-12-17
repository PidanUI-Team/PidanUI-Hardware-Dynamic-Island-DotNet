using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using DynamicIsland.Models;
using DynamicIsland.Services.Interfaces;
using SkipUACService;

namespace DynamicIsland.Services;

/// <summary>管理免 UAC 启动服务；普通用户通过管道请求服务在活动桌面会话中启动主程序。</summary>
public sealed class SkipUacService : ISkipUacService
{
    private static readonly UTF8Encoding Utf8 = new(false);
    private readonly ILogService _log;

    public SkipUacService(ILogService log) => _log = log;

    public bool IsAdministrator
    {
        get
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    public bool IsInstalled
    {
        get { using ServiceController? controller = QueryService(); return controller is not null; }
    }

    public bool IsRunning
    {
        get { using ServiceController? controller = QueryService(); return controller?.Status == ServiceControllerStatus.Running; }
    }

    public bool IsEnabled
    {
        get
        {
            try { return ServiceSettings.Load().Enabled; }
            catch { return false; }
        }
    }

    public string StatusMessage { get; private set; } = string.Empty;

    public void SetEnabled(bool enabled)
    {
        if (!IsAdministrator)
        {
            StatusMessage = "仅以管理员身份运行时可以修改此开关";
            return;
        }

        try
        {
            ServiceSettings settings = ServiceSettings.Load();
            settings.ExecutablePath = Environment.ProcessPath
                ?? throw new InvalidOperationException("无法获取主程序路径");
            settings.Enabled = enabled;
            settings.Save();

            if (enabled)
            {
                string servicePath = Path.Combine(AppContext.BaseDirectory, AppConstants.skipUacServiceFileName);
                if (!File.Exists(servicePath))
                {
                    throw new FileNotFoundException($"未找到 {AppConstants.skipUacServiceFileName}，请确认服务程序已随主程序发布", servicePath);
                }
                if (!IsInstalled)
                {
                    RunSc("create", ServiceSettings.ServiceName, "binPath=", $"\"{servicePath}\"",
                        "start=", "auto", "DisplayName=", "PidanUI Dynamic Island Skip UAC Service");
                }
                using ServiceController? controller = QueryService();
                if (controller is not null && controller.Status != ServiceControllerStatus.Running)
                {
                    if (controller.Status == ServiceControllerStatus.Stopped)
                    {
                        controller.Start();
                    }
                    controller.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(15));
                }
                StatusMessage = "已开启：下次可直接启动灵动岛而不弹出 UAC";
            }
            else
            {
                StatusMessage = "已关闭：下次启动灵动岛将按普通权限运行";
            }
            _log.Info(StatusMessage);
        }
        catch (Exception ex)
        {
            StatusMessage = $"服务设置失败：{ex.Message}";
            _log.Error(StatusMessage, ex);
        }
    }

    public bool TryLaunchAndExit()
    {
        if (!IsEnabled)
        {
            return false;
        }
        try
        {
            using NamedPipeClientStream pipe = new(".", ServiceSettings.PipeName, PipeDirection.InOut);
            pipe.Connect(1500);
            using StreamWriter writer = new(pipe, Utf8, 1024, true) { AutoFlush = true };
            using StreamReader reader = new(pipe, Utf8, false, 1024, true);
            writer.WriteLine("launch");
            string? response = reader.ReadLine();
            if (response == "ok")
            {
                return true;
            }
            _log.Info($"免 UAC 启动未完成，将使用普通权限运行：{response}");
        }
        catch (Exception ex) when (ex is IOException or System.TimeoutException or UnauthorizedAccessException)
        {
            _log.Info($"免 UAC 服务不可用，将使用普通权限运行：{ex.Message}");
        }
        return false;
    }

    private static ServiceController? QueryService()
    {
        try
        {
            return new ServiceController(ServiceSettings.ServiceName);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static void RunSc(params string[] arguments)
    {
        ProcessStartInfo start = new("sc.exe") { UseShellExecute = false, CreateNoWindow = true };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }
        using Process process = Process.Start(start)
            ?? throw new InvalidOperationException("无法启动服务安装程序");
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"服务安装失败（sc.exe 退出码 {process.ExitCode}）");
        }
    }
}

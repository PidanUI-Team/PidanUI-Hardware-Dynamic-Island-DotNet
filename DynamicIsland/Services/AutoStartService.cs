using System.IO;
using System.Reflection;
using DynamicIsland.Services.Interfaces;

namespace DynamicIsland.Services;

/// <summary>用启动文件夹 .lnk 替代旧 VBS；通过反射调用 WScript.Shell，不引 Interop 包。</summary>
public sealed class AutoStartService : IAutoStartService
{
    private static readonly string StartupFolder = Environment.GetFolderPath(
        Environment.SpecialFolder.Startup);

    public string ShortcutPath => Path.Combine(StartupFolder, "灵动岛硬件状态.lnk");

    private static string LegacyVbsPath => Path.Combine(StartupFolder, "动态岛硬件状态.vbs");

    public bool IsEnabled => File.Exists(ShortcutPath);

    public void SetEnabled(bool enabled)
    {
        try
        {
            if (enabled)
            {
                CreateShortcut();
            }
            else if (File.Exists(ShortcutPath))
            {
                File.Delete(ShortcutPath);
            }
        }
        catch
        {
            // 策略禁用 COM 时不影响主程序运行。
        }
    }

    public void MigrateLegacyVbs()
    {
        try
        {
            if (!File.Exists(LegacyVbsPath))
            {
                return;
            }

            if (!File.Exists(ShortcutPath))
            {
                CreateShortcut();
            }

            // 两者并存时必须删除 VBS，否则开机双启。
            File.Delete(LegacyVbsPath);
        }
        catch
        {
            // 迁移失败保留原文件，下次启动再试。
        }
    }

    // ==== 快捷方式创建 ====
    // Environment.ProcessPath 指向 apphost exe，而不是 dotnet 或脚本。
    private void CreateShortcut()
    {
        Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType is null)
        {
            return;
        }

        object? shell = Activator.CreateInstance(shellType);
        object? link = shellType.InvokeMember(
            "CreateShortcut", BindingFlags.InvokeMethod, null, shell, [ShortcutPath]);
        if (link is null)
        {
            return;
        }

        shellType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, link,
            [Environment.ProcessPath ?? "DynamicIsland.exe"]);
        shellType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, link,
            [AppContext.BaseDirectory]);
        shellType.InvokeMember("Description", BindingFlags.SetProperty, null, link,
            ["灵动岛 · 硬件状态"]);
        shellType.InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
    }
}

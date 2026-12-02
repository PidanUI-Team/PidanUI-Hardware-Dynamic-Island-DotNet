namespace DynamicIsland.Services.Interfaces;

/// <summary>开机自启：以启动文件夹 .lnk 为准，兼容旧 VBS。</summary>
public interface IAutoStartService
{
    bool IsEnabled { get; }
    string ShortcutPath { get; }
    void SetEnabled(bool enabled);
    void MigrateLegacyVbs();
}

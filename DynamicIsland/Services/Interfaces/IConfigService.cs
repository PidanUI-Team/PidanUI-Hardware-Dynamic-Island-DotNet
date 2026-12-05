namespace DynamicIsland.Services.Interfaces;

/// <summary>设置配置服务：兼容旧 JSON 并保留未知键，全部写入本地文件。</summary>
public interface IConfigService
{
    string Theme { get; }
    bool Photos { get; }
    int PhotoInterval { get; }
    int RefreshInterval { get; }
    bool FullscreenHide { get; }
    bool Topmost { get; }
    string ConfigPath { get; }
    event EventHandler? Changed;
    void SetTheme(string theme);
    void SetPhotos(bool enabled);
    void SetPhotoInterval(int seconds);
    void SetRefreshInterval(int seconds);
    void SetFullscreenHide(bool enabled);
    void SetTopmost(bool enabled);
}

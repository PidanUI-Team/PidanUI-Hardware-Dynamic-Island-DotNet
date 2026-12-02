namespace DynamicIsland.Services.Interfaces;

/// <summary>三键配置服务：兼容旧 JSON 并保留未知键。</summary>
public interface IConfigService
{
    string Theme { get; }
    bool Photos { get; }
    int PhotoInterval { get; }
    string ConfigPath { get; }
    event EventHandler? Changed;
    void SetTheme(string theme);
    void SetPhotos(bool enabled);
    void SetPhotoInterval(int seconds);
}

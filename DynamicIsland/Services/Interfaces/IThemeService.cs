using DynamicIsland.Models;

namespace DynamicIsland.Services.Interfaces;

/// <summary>主题服务：用户主题与实际生效主题分离，轮换期间锁经典黑。</summary>
public interface IThemeService
{
    string CurrentKey { get; }
    ThemePalette Palette { get; }
    bool IsLocked { get; }
    IReadOnlyList<(string Key, string Label)> Themes { get; }
    event EventHandler? ThemeChanged;
    void SetTheme(string key);
    void LockDark();
    void RestoreUserTheme();
}

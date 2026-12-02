using DynamicIsland.Models;
using DynamicIsland.Services.Interfaces;
using DynamicIsland.Themes;

namespace DynamicIsland.Services;

/// <summary>用户主题与生效主题分离；轮换锁 dark 时不回写配置。</summary>
public sealed class ThemeService(IConfigService config) : IThemeService
{
    private bool _locked;

    private readonly IConfigService _config = config;
    private string _currentKey = config.Theme;

    public event EventHandler? ThemeChanged;

    public string CurrentKey => _currentKey;

    public ThemePalette Palette { get; private set; } = ThemeCatalog.Get(config.Theme);

    public bool IsLocked => _locked;

    public IReadOnlyList<(string Key, string Label)> Themes { get; } =
        ThemeCatalog.Keys.Select(key => (key, ThemeCatalog.Get(key).Label)).ToArray();

    public void SetTheme(string key)
    {
        if (_locked)
        {
            return;
        }

        _currentKey = ThemeCatalog.Keys.Contains(key) ? key : "dark";
        Palette = ThemeCatalog.Get(_currentKey);
        _config.SetTheme(_currentKey);
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    public void LockDark()
    {
        _locked = true;
        Palette = ThemeCatalog.Dark;
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    public void RestoreUserTheme()
    {
        _locked = false;
        _currentKey = _config.Theme;
        Palette = ThemeCatalog.Get(_currentKey);
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }
}

using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using DynamicIsland.Models;
using DynamicIsland.Services.Interfaces;
using DynamicIsland.Themes;

namespace DynamicIsland.Services;

/// <summary>
/// 旧配置兼容：只替换已知键，未知键原样写回；写盘采用临时文件原子替换。
/// 所有设置都落在 config.json，不写注册表。
/// </summary>
public sealed class ConfigService : IConfigService
{
    private readonly JsonObject _root;
    private readonly JsonSerializerOptions _options = new()
    {
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public ConfigService()
    {
        string folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            AppConstants.ConfigFolder);
        ConfigPath = Path.Combine(folder, AppConstants.ConfigFile);
        _root = Load();
    }

    public event EventHandler? Changed;

    public string ConfigPath { get; }

    public string Theme
    {
        get
        {
            string? value = ReadString("theme");
            return ThemeCatalog.Keys.Contains(value) ? value! : "dark";
        }
    }

    public bool Photos => ReadBool("photos") ?? true;

    public int PhotoInterval
    {
        get
        {
            int value = ReadInt("photo_interval") ?? AppConstants.DefaultPhotoInterval;
            return Math.Clamp(value, 2, 600);
        }
    }

    public int RefreshInterval
    {
        get
        {
            int value = ReadInt("refresh_interval") ?? 1;
            return value is 1 or 2 or 5 ? value : 1;
        }
    }

    public bool FullscreenHide => ReadBool("fullscreen_hide") ?? false;

    public bool Topmost => ReadBool("topmost") ?? true;

    public void SetTheme(string theme)
    {
        if (!ThemeCatalog.Keys.Contains(theme))
        {
            theme = "dark";
        }

        if (ReadString("theme") == theme)
        {
            return;
        }

        _root["theme"] = theme;
        SaveAndNotify();
    }

    public void SetPhotos(bool enabled)
    {
        if ((ReadBool("photos") ?? true) == enabled)
        {
            return;
        }

        _root["photos"] = enabled;
        SaveAndNotify();
    }

    public void SetPhotoInterval(int seconds)
    {
        int value = Math.Clamp(seconds, 2, 600);
        if ((ReadInt("photo_interval") ?? AppConstants.DefaultPhotoInterval) == value)
        {
            return;
        }

        _root["photo_interval"] = value;
        SaveAndNotify();
    }

    public void SetRefreshInterval(int seconds)
    {
        int value = seconds is 1 or 2 or 5 ? seconds : 1;
        if (RefreshInterval == value)
        {
            return;
        }

        _root["refresh_interval"] = value;
        SaveAndNotify();
    }

    public void SetFullscreenHide(bool enabled)
    {
        if (FullscreenHide == enabled)
        {
            return;
        }

        _root["fullscreen_hide"] = enabled;
        SaveAndNotify();
    }

    public void SetTopmost(bool enabled)
    {
        if (Topmost == enabled)
        {
            return;
        }

        _root["topmost"] = enabled;
        SaveAndNotify();
    }

    // ==== 读写实现 ====
    private JsonObject Load()
    {
        try
        {
            if (!File.Exists(ConfigPath))
            {
                return new JsonObject();
            }

            return JsonNode.Parse(File.ReadAllText(ConfigPath)) as JsonObject ?? new JsonObject();
        }
        catch
        {
            // 损坏的配置不立即覆盖，等用户首次改动时才原子写回。
            return new JsonObject();
        }
    }

    private string? ReadString(string key)
        => _root.TryGetPropertyValue(key, out JsonNode? node) && node is JsonValue value
           && value.TryGetValue<string>(out string? result)
            ? result
            : null;

    private bool? ReadBool(string key)
        => _root.TryGetPropertyValue(key, out JsonNode? node) && node is JsonValue value
           && value.TryGetValue<bool>(out bool result)
            ? result
            : null;

    private int? ReadInt(string key)
        => _root.TryGetPropertyValue(key, out JsonNode? node) && node is JsonValue value
           && value.TryGetValue<int>(out int result)
            ? result
            : null;

    private void SaveAndNotify()
    {
        try
        {
            string? folder = Path.GetDirectoryName(ConfigPath);
            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
            }

            string temp = ConfigPath + ".tmp";
            File.WriteAllText(temp, _root.ToJsonString(_options));
            File.Move(temp, ConfigPath, overwrite: true);
        }
        catch
        {
            // 配置写失败不影响主程序运行。
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }
}

using System.Collections.Concurrent;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using DynamicIsland.Models;
using DynamicIsland.Services.Interfaces;
using DynamicIsland.Themes;
using MonitorModule.Models;

namespace DynamicIsland.Services;

/// <summary>
/// 旧配置兼容：只替换已知键，未知键原样写回；写盘采用临时文件原子替换。
/// 串行化与磁盘写入由后台单线程执行，UI 线程只做内存修改与序列化快照，不再同步落盘。
/// 所有设置都落在 config.json，不写注册表。
/// </summary>
public sealed class ConfigService : IConfigService, IDisposable
{
    private readonly JsonObject _root;
    // 配置写盘队列：调用线程只入队快照，后台单线程按顺序执行临时文件替换，保证写在界面前后有序。
    private readonly BlockingCollection<(string Json, bool Backup)> _pendingSaves = new();
    private readonly Task _writer;
    private bool _disposed;
    // 配置键与监控项的映射；未写入配置的项默认启用。
    private static readonly IReadOnlyDictionary<MetricKind, string> MetricKeys =
        new Dictionary<MetricKind, string>
        {
            [MetricKind.Cpu] = "cpu",
            [MetricKind.Memory] = "mem",
            [MetricKind.Gpu] = "gpu",
            [MetricKind.Disk] = "disk",
            [MetricKind.Battery] = "bat",
            [MetricKind.Network] = "net",
            [MetricKind.Volume] = "vol",
            [MetricKind.Brightness] = "bri",
            [MetricKind.Bluetooth] = "bt",
            [MetricKind.Wifi] = "wifi",
        };

    // 原始文件存在但无法解析时置位，首次写盘前先备份原文件，避免手工维护的未知内容丢失。
    private bool _backupOriginalBeforeSave;
    private readonly JsonSerializerOptions _options = new()
    {
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public ConfigService()
    {
        _writer = Task.Run(WriteLoop);

        // 配置随程序放在安装目录，避免用户目录策略/权限差异；目录不可写时主程序会先提权。
        ConfigPath = Path.Combine(AppContext.BaseDirectory, AppConstants.ConfigFile);
        _root = Load();
        Migrate();
    }

    /// <summary>
    /// 按 config_version 做前向迁移：只删已知下线键、写回新版本号，未知键原样保留。
    /// 版本号高于当前（配置来自更新版本）时整份跳过，不删键也不回写版本——
    /// 这样用户回滚到旧程序后，旧代码仍能读到这里认识的全部键，未知的键则被忽略。
    /// </summary>
    private void Migrate()
    {
        int stored = ReadInt(AppConstants.ConfigVersionKey) ?? 0;
        if (stored > AppConstants.ConfigSchemaVersion)
        {
            return;
        }

        bool changed = false;
        // ==== v0 -> v1 ====
        // 「全屏时自动隐藏」已下线，全屏遮挡改由关闭「置顶灵动岛」实现。
        if (stored < 1 && _root.Remove(AppConstants.LegacyFullscreenHideKey))
        {
            changed = true;
        }

        if (stored != AppConstants.ConfigSchemaVersion)
        {
            _root[AppConstants.ConfigVersionKey] = AppConstants.ConfigSchemaVersion;
            changed = true;
        }

        if (changed)
        {
            Save();
        }
    }

    public int ConfigSchemaVersion => ReadInt(AppConstants.ConfigVersionKey) ?? 0;

    /// <summary>升级安装前把当前配置另存为带版本号的备份；返回备份路径，失败返回 null。</summary>
    public string? BackupForUpgrade()
    {
        string backup = $"{ConfigPath}.v{ConfigSchemaVersion}.bak";
        try
        {
            if (!File.Exists(ConfigPath))
            {
                return null;
            }

            File.Copy(ConfigPath, backup, overwrite: true);
            return backup;
        }
        catch
        {
            // 备份失败不阻塞升级流程；调用方据此决定是否为 null 提示用户。
            return null;
        }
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

    public bool Photos => ReadBool("photos") ?? false;

    public int PhotoInterval
    {
        get
        {
            int value = ReadInt("photo_interval") ?? AppConstants.DefaultPhotoInterval;
            return Math.Clamp(value, 5, 3600);
        }
    }

    // 缺省保持旧行为：自动轮换开启。
    public bool PhotoAutoRotation => ReadBool("photo_auto_rotate") ?? true;

    // 缺省保持旧行为：顺序轮换，随机轮换关闭。
    public bool PhotoRandom => ReadBool("photo_random") ?? false;

    public int RefreshInterval
    {
        get
        {
            int value = ReadInt("refresh_interval") ?? 1;
            return value is 1 or 2 or 5 ? value : 1;
        }
    }

    // 默认不置顶：关闭置顶后全屏应用会自然盖住灵动岛，无需额外的全屏隐藏逻辑。
    public bool Topmost => ReadBool("topmost") ?? false;

    // 默认询问用户：静默重启会吞掉"出了什么问题"的信号，只在用户明确选择后才用。
    public bool SilentRestart => ReadBool("silent_restart") ?? false;

    // 默认自动：保持「GitHub 优先、失败回退 AtomGit」，用户显式指定源时才收窄链路。
    public UpdateSourcePreference UpdateSource =>
        ReadString("update_source")?.ToLowerInvariant() switch
        {
            "github" => UpdateSourcePreference.GitHub,
            "atomgit" => UpdateSourcePreference.AtomGit,
            _ => UpdateSourcePreference.Auto,
        };

    // 默认关闭：自动更新会静默替换正在运行的程序，必须由用户主动开启。
    public bool AutoUpdate => ReadBool("auto_update") ?? false;

    // 默认 -1：在全部 GPU 中取最大占用率。 corrupt / 越界值都回落到该口径。
    public int SelectedGpuIndex
    {
        get
        {
            int value = ReadInt("gpu_index") ?? -1;
            return value >= -1 ? value : -1;
        }
    }

    public IReadOnlySet<MetricKind> EnabledMetrics
    {
        get
        {
            HashSet<MetricKind> enabled = [];
            foreach (MetricKind kind in MetricKeys.Keys)
            {
                if (IsMetricEnabled(kind))
                {
                    enabled.Add(kind);
                }
            }

            return enabled;
        }
    }

    public bool IsMetricEnabled(MetricKind kind)
    {
        if (!MetricKeys.TryGetValue(kind, out string? key))
        {
            return true;
        }

        return ReadMetricBool(key) ?? IsDefaultMetricEnabled(kind);
    }

    public bool? GetMetricSetting(MetricKind kind)
        => MetricKeys.TryGetValue(kind, out string? key) ? ReadMetricBool(key) : null;

    /// <summary>原六列默认启用；新增的音量/亮度/蓝牙/Wi-Fi 四列默认隐藏（音量在台式机由界面补开）。</summary>
    private static bool IsDefaultMetricEnabled(MetricKind kind)
        => kind is not (MetricKind.Volume or MetricKind.Brightness or MetricKind.Bluetooth or MetricKind.Wifi);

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
        // 默认值与 Photos 属性保持一致（缺省为 false），否则首次开启时会误判为"无变化"而不落盘。
        if (Photos == enabled)
        {
            return;
        }

        _root["photos"] = enabled;
        SaveAndNotify();
    }

    public void SetPhotoInterval(int seconds)
    {
        int value = Math.Clamp(seconds, 5, 3600);
        if ((ReadInt("photo_interval") ?? AppConstants.DefaultPhotoInterval) == value)
        {
            return;
        }

        _root["photo_interval"] = value;
        SaveAndNotify();
    }

    public void SetPhotoAutoRotation(bool enabled)
    {
        if (PhotoAutoRotation == enabled)
        {
            return;
        }

        _root["photo_auto_rotate"] = enabled;
        SaveAndNotify();
    }

    public void SetPhotoRandom(bool enabled)
    {
        if (PhotoRandom == enabled)
        {
            return;
        }

        _root["photo_random"] = enabled;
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

    public void SetTopmost(bool enabled)
    {
        if (Topmost == enabled)
        {
            return;
        }

        _root["topmost"] = enabled;
        SaveAndNotify();
    }

    // 缺省 1x：只有用户在下拉里选过倍率才放大；超出三档的脏值一律按 1x 处理，避免把界面撑出屏幕。
    public double IslandScale
    {
        get
        {
            double value = ReadDouble("island_scale") ?? AppConstants.DefaultIslandScale;
            return AppConstants.IslandScaleOptions.Contains(value) ? value : AppConstants.DefaultIslandScale;
        }
    }

    public void SetSilentRestart(bool enabled)
    {
        if (SilentRestart == enabled)
        {
            return;
        }

        _root["silent_restart"] = enabled;
        SaveAndNotify();
    }

    public void SetUpdateSource(UpdateSourcePreference source)
    {
        if (UpdateSource == source)
        {
            return;
        }

        _root["update_source"] = source switch
        {
            UpdateSourcePreference.GitHub => "github",
            UpdateSourcePreference.AtomGit => "atomgit",
            _ => "auto",
        };
        SaveAndNotify();
    }

    public void SetAutoUpdate(bool enabled)
    {
        if (AutoUpdate == enabled)
        {
            return;
        }

        _root["auto_update"] = enabled;
        SaveAndNotify();
    }

    public void SetIslandScale(double scale)
    {
        // 只接受下拉里存在的档位：手工改配置写进 1.37 这种值不会落盘，读回也按 1x 处理。
        if (!AppConstants.IslandScaleOptions.Contains(scale) || IslandScale == scale)
        {
            return;
        }

        _root["island_scale"] = scale;
        SaveAndNotify();
    }

    public void SetSelectedGpuIndex(int index)
    {
        int value = index >= -1 ? index : -1;
        if (SelectedGpuIndex == value)
        {
            return;
        }

        _root["gpu_index"] = value;
        SaveAndNotify();
    }

    public void SetMetricEnabled(MetricKind kind, bool enabled)
    {
        if (!MetricKeys.TryGetValue(kind, out string? key) || IsMetricEnabled(kind) == enabled)
        {
            return;
        }

        if (_root["metrics"] is not JsonObject metrics)
        {
            metrics = new JsonObject();
            _root["metrics"] = metrics;
        }

        metrics[key] = enabled;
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

            if (JsonNode.Parse(File.ReadAllText(ConfigPath)) is not JsonObject root)
            {
                // 文件存在但不是合法 JSON 对象。
                _backupOriginalBeforeSave = true;
                return new JsonObject();
            }

            return root;
        }
        catch
        {
            // 读取失败（文件被占用 / IO 错误）同样先标记备份。
            _backupOriginalBeforeSave = true;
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

    private double? ReadDouble(string key)
        => _root.TryGetPropertyValue(key, out JsonNode? node) && node is JsonValue value
           && value.TryGetValue<double>(out double result)
            ? result
            : null;

    private bool? ReadMetricBool(string key)
        => _root["metrics"] is JsonObject metrics
           && metrics.TryGetPropertyValue(key, out JsonNode? node)
           && node is JsonValue value
           && value.TryGetValue<bool>(out bool result)
            ? result
            : null;

    private void Save()
    {
        if (_disposed)
        {
            return;
        }

        // 调用线程只做内存序列化快照，磁盘写入交给后台单线程；备份标记随快照一并交接。
        bool backup = _backupOriginalBeforeSave;
        _backupOriginalBeforeSave = false;
        string json;
        try
        {
            json = _root.ToJsonString(_options);
        }
        catch
        {
            _backupOriginalBeforeSave = backup;
            return;
        }

        try
        {
            _pendingSaves.Add((json, backup));
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            // 与 Dispose 并发时队列已关闭，退出阶段丢弃本次写盘即可。
        }
    }

    private void WriteLoop()
    {
        foreach ((string json, bool backup) in _pendingSaves.GetConsumingEnumerable())
        {
            try
            {
                string? folder = Path.GetDirectoryName(ConfigPath);
                if (!string.IsNullOrEmpty(folder))
                {
                    Directory.CreateDirectory(folder);
                }

                if (backup)
                {
                    try
                    {
                        File.Copy(ConfigPath, ConfigPath + ".bak", overwrite: true);
                    }
                    catch
                    {
                        // 备份失败不阻塞保存。
                    }
                }

                string temp = ConfigPath + ".tmp";
                File.WriteAllText(temp, json);
                File.Move(temp, ConfigPath, overwrite: true);
            }
            catch
            {
                // 配置写失败不影响主程序运行。
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _pendingSaves.CompleteAdding();
        try
        {
            // 退出前等待未落盘的配置写完，避免刚改的设置丢失。
            _ = _writer.Wait(TimeSpan.FromSeconds(1));
        }
        catch
        {
            // 退出路径不抛异常。
        }

        _pendingSaves.Dispose();
    }

    private void SaveAndNotify()
    {
        Save();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

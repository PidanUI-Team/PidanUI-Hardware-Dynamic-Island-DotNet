using System.Text.Json;
using System.Text.Json.Serialization;

namespace SkipUACService;

public sealed class ServiceSettings
{
    public const string ServiceName = "PidanUI_DynamicIsland_SkipUACService";
    public const string PipeName = "PidanUI.SkipUACService.Launcher";
    public static string DirectoryPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "PidanUI", "SkipUACService");
    public static string FilePath => Path.Combine(DirectoryPath, "settings.json");

    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }

    [JsonPropertyName("executablePath")]
    public string? ExecutablePath { get; set; }

    public static ServiceSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                return JsonSerializer.Deserialize<ServiceSettings>(File.ReadAllText(FilePath)) ?? new();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // 配置损坏或暂时不可读时保持关闭，避免误启动其他程序。
        }
        return new ServiceSettings();
    }

    public void Save()
    {
        Directory.CreateDirectory(DirectoryPath);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
    }
}

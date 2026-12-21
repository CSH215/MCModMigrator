using System.Text.Json;

namespace MCModMigrator.Core.Storage;

/// <summary>用户设置（存 <c>%LOCALAPPDATA%\MCModMigrator\settings.json</c>，不写进 .minecraft）。</summary>
public sealed class AppSettings
{
    /// <summary>上次记住的 .minecraft 根目录。</summary>
    public string? MinecraftRoot { get; set; }

    /// <summary>User-Agent 里的联系方式（邮箱或 GitHub 用户名），Modrinth 要求带上。</summary>
    public string? UserAgentContact { get; set; }

    public int MaxConcurrency { get; set; } = 8;

    public string? LastSourceVersionId { get; set; }

    public string? LastTargetVersionId { get; set; }

    /// <summary>首次运行的红线确认是否已展示过。</summary>
    public bool RedLineNoticeAccepted { get; set; }

    /// <summary>只匹配正式版。</summary>
    public bool ReleaseOnly { get; set; }

    /// <summary>自定义日志目录；null / 空 = 用默认 <c>%LOCALAPPDATA%\MCModMigrator\logs</c>。</summary>
    public string? LogsDirectory { get; set; }

    /// <summary>自定义下载暂存目录；null / 空 = 默认。</summary>
    public string? StagingDirectory { get; set; }

    /// <summary>自定义导出目录；null / 空 = 默认。</summary>
    public string? ExportDirectory { get; set; }

    /// <summary>主题：system / light / dark。</summary>
    public string ThemeMode { get; set; } = "system";

    /// <summary>左侧导航是否折叠（只显示图标）。</summary>
    public bool NavCollapsed { get; set; }

    /// <summary>用户手动指定的 MC 版本号（版本目录名 → MC 版本），json 里读不到时用。</summary>
    public Dictionary<string, string> ManualMinecraftVersions { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public const string DefaultUserAgentContact = "https://github.com/CSH215/MCModMigrator";

    /// <summary>
    /// 拼出 Modrinth 要求的 User-Agent：<c>MCModMigrator/&lt;版本&gt; (联系方式)</c>。
    /// 官方明确要求不能只报 HTTP 库名（如 okhttp），否则会被重点限流/封禁。
    /// </summary>
    public string BuildUserAgent(string? clientVersion = null)
    {
        var contact = string.IsNullOrWhiteSpace(UserAgentContact) ? DefaultUserAgentContact : UserAgentContact!.Trim();
        var version = string.IsNullOrWhiteSpace(clientVersion) ? "1.0.1" : clientVersion!.Trim();
        return $"MCModMigrator/{version} ({contact})";
    }
}

/// <summary>设置的读写。任何异常都不能让程序起不来。</summary>
public sealed class SettingsStore
{
    private readonly string _filePath;

    public SettingsStore(string? filePath = null)
    {
        _filePath = string.IsNullOrWhiteSpace(filePath) ? AppPaths.SettingsFile : filePath!;
    }

    public string FilePath => _filePath;

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return new AppSettings();
            }

            var json = File.ReadAllText(_filePath);
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
            });

            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return new AppSettings();
            }

            var settings = new AppSettings
            {
                MinecraftRoot = GetString(root, "minecraftRoot"),
                UserAgentContact = GetString(root, "userAgentContact"),
                MaxConcurrency = GetInt(root, "maxConcurrency") ?? 8,
                LastSourceVersionId = GetString(root, "lastSourceVersionId"),
                LastTargetVersionId = GetString(root, "lastTargetVersionId"),
                RedLineNoticeAccepted = GetBool(root, "redLineNoticeAccepted") ?? false,
                ReleaseOnly = GetBool(root, "releaseOnly") ?? false,
                LogsDirectory = GetString(root, "logsDirectory"),
                StagingDirectory = GetString(root, "stagingDirectory"),
                ExportDirectory = GetString(root, "exportDirectory"),
                ThemeMode = GetString(root, "themeMode") ?? "system",
                NavCollapsed = GetBool(root, "navCollapsed") ?? false,
            };

            if (root.TryGetProperty("manualMinecraftVersions", out var manual) && manual.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in manual.EnumerateObject())
                {
                    if (property.Value.ValueKind == JsonValueKind.String && property.Value.GetString() is { Length: > 0 } value)
                    {
                        settings.ManualMinecraftVersions[property.Name] = value;
                    }
                }
            }

            settings.MaxConcurrency = Math.Clamp(settings.MaxConcurrency, 1, 16);
            return settings;
        }
        catch (Exception)
        {
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        try
        {
            var directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            using var stream = File.Create(_filePath);
            using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
            writer.WriteStartObject();
            writer.WriteString("minecraftRoot", settings.MinecraftRoot);
            writer.WriteString("userAgentContact", settings.UserAgentContact);
            writer.WriteNumber("maxConcurrency", Math.Clamp(settings.MaxConcurrency, 1, 16));
            writer.WriteString("lastSourceVersionId", settings.LastSourceVersionId);
            writer.WriteString("lastTargetVersionId", settings.LastTargetVersionId);
            writer.WriteBoolean("redLineNoticeAccepted", settings.RedLineNoticeAccepted);
            writer.WriteBoolean("releaseOnly", settings.ReleaseOnly);
            writer.WriteString("logsDirectory", settings.LogsDirectory);
            writer.WriteString("stagingDirectory", settings.StagingDirectory);
            writer.WriteString("exportDirectory", settings.ExportDirectory);
            writer.WriteString("themeMode", settings.ThemeMode);
            writer.WriteBoolean("navCollapsed", settings.NavCollapsed);
            writer.WriteStartObject("manualMinecraftVersions");
            foreach (var pair in settings.ManualMinecraftVersions)
            {
                writer.WriteString(pair.Key, pair.Value);
            }

            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        catch (Exception)
        {
            // 设置存不下来不影响主流程
        }
    }

    private static string? GetString(JsonElement element, string name)
        => element.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;

    private static int? GetInt(JsonElement element, string name)
        => element.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.Number && property.TryGetInt32(out var value)
            ? value
            : null;

    private static bool? GetBool(JsonElement element, string name)
        => element.TryGetProperty(name, out var property) && property.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? property.GetBoolean()
            : null;
}

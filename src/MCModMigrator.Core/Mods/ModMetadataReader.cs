using System.IO.Compression;
using System.Text;
using System.Text.Json;
using MCModMigrator.Core.Minecraft;

namespace MCModMigrator.Core.Mods;

/// <summary>从 jar 内元数据读出来的信息。</summary>
public sealed class ModMetadata
{
    public string? ModId { get; set; }

    public string? DisplayName { get; set; }

    public string? Version { get; set; }

    /// <summary>元数据里指向的图标路径（jar 内相对路径）。</summary>
    public string? IconPath { get; set; }

    public string? Description { get; set; }

    public LoaderType? Loader { get; set; }

    public string? MetadataFile { get; set; }

    public List<string> Warnings { get; } = new();
}

/// <summary>
/// 读 jar 内元数据，顺序（按方案 §6.3）：
/// <c>fabric.mod.json</c> → <c>META-INF/neoforge.mods.toml</c> → <c>META-INF/mods.toml</c>
/// → <c>mcmod.info</c> → <c>quilt.mod.json</c>，取第一个存在的。
/// </summary>
public static class ModMetadataReader
{
    private const long MaxIconBytes = 4 * 1024 * 1024;

    private static readonly string[] MetadataCandidates =
    {
        "fabric.mod.json",
        "META-INF/neoforge.mods.toml",
        "META-INF/mods.toml",
        "mcmod.info",
        "quilt.mod.json",
    };

    /// <summary>读元数据；一个都读不到返回 null（坏 jar 由上层标「无法解析」，不中断）。</summary>
    public static ModMetadata? Read(ZipArchive archive)
    {
        foreach (var candidate in MetadataCandidates)
        {
            var entry = FindEntry(archive, candidate);
            if (entry is null)
            {
                continue;
            }

            try
            {
                var text = ReadAllText(entry);
                var metadata = candidate.ToLowerInvariant() switch
                {
                    "fabric.mod.json" => ParseFabricModJson(text),
                    "quilt.mod.json" => ParseQuiltModJson(text),
                    "mcmod.info" => ParseMcmodInfo(text),
                    _ => ParseToml(text, candidate),
                };

                if (metadata is not null)
                {
                    metadata.MetadataFile = candidate;
                    metadata.Loader ??= GuessLoaderFromFile(candidate);
                    NormalizeVersion(archive, metadata);
                    return metadata;
                }
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException or FormatException)
            {
                // 换下一个候选文件继续试
            }
        }

        return null;
    }

    /// <summary>按元数据指向的路径读图标；读不到则退回 icon.png / logo.png / pack.png。</summary>
    public static byte[]? ReadIcon(ZipArchive archive, string? iconPath)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(iconPath))
        {
            candidates.Add(iconPath!);
        }

        candidates.AddRange(new[] { "icon.png", "logo.png", "pack.png" });

        foreach (var candidate in candidates)
        {
            var entry = FindEntry(archive, NormalizeEntryPath(candidate));
            if (entry is null || entry.Length <= 0 || entry.Length > MaxIconBytes)
            {
                continue;
            }

            try
            {
                using var stream = entry.Open();
                using var memory = new MemoryStream((int)entry.Length);
                stream.CopyTo(memory);
                return memory.ToArray();
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
                // 图标读失败不算致命，用占位图
            }
        }

        return null;
    }

    /// <summary>按名字找 zip 条目，忽略大小写和开头斜杠。</summary>
    public static ZipArchiveEntry? FindEntry(ZipArchive archive, string name)
    {
        var normalized = NormalizeEntryPath(name);
        var entry = archive.GetEntry(normalized);
        if (entry is not null)
        {
            return entry;
        }

        foreach (var candidate in archive.Entries)
        {
            if (string.Equals(NormalizeEntryPath(candidate.FullName), normalized, StringComparison.OrdinalIgnoreCase))
            {
                return candidate;
            }
        }

        return null;
    }

    public static string NormalizeEntryPath(string path)
        => path.Replace('\\', '/').TrimStart('/', '.').Trim();

    private static LoaderType? GuessLoaderFromFile(string metadataFile) => metadataFile.ToLowerInvariant() switch
    {
        "fabric.mod.json" => LoaderType.Fabric,
        "quilt.mod.json" => LoaderType.Quilt,
        "mcmod.info" => LoaderType.Forge,
        var name when name.Contains("neoforge") => LoaderType.NeoForge,
        var name when name.Contains("mods.toml") => LoaderType.Forge,
        _ => null,
    };

    /// <summary>
    /// <c>${file.jarVersion}</c> 是占位符，不是真实版本号。
    /// 遇到就丢掉，改从 MANIFEST.MF 的 Implementation-Version 取。
    /// </summary>
    private static void NormalizeVersion(ZipArchive archive, ModMetadata metadata)
    {
        if (string.IsNullOrWhiteSpace(metadata.Version))
        {
            metadata.Version = ReadManifestVersion(archive);
            return;
        }

        if (metadata.Version.Contains("${", StringComparison.Ordinal))
        {
            metadata.Version = ReadManifestVersion(archive);
        }
    }

    private static string? ReadManifestVersion(ZipArchive archive)
    {
        var entry = FindEntry(archive, "META-INF/MANIFEST.MF");
        if (entry is null)
        {
            return null;
        }

        try
        {
            foreach (var line in ReadAllText(entry).Split('\n'))
            {
                var trimmed = line.Trim();
                if (trimmed.StartsWith("Implementation-Version:", StringComparison.OrdinalIgnoreCase))
                {
                    var value = trimmed["Implementation-Version:".Length..].Trim();
                    return value.Length == 0 ? null : value;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException)
        {
            return null;
        }

        return null;
    }

    private static ModMetadata? ParseFabricModJson(string text)
    {
        using var document = JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var metadata = new ModMetadata
        {
            ModId = GetString(root, "id"),
            DisplayName = GetString(root, "name"),
            Version = GetString(root, "version"),
            Description = GetString(root, "description"),
            IconPath = ReadIconProperty(root, "icon"),
            Loader = LoaderType.Fabric,
        };

        if (metadata.ModId is null && metadata.DisplayName is null)
        {
            return null;
        }

        return metadata;
    }

    private static ModMetadata? ParseQuiltModJson(string text)
    {
        using var document = JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("quilt_loader", out var loader) ||
            loader.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        string? name = null;
        string? icon = null;
        if (loader.TryGetProperty("metadata", out var metadataElement) && metadataElement.ValueKind == JsonValueKind.Object)
        {
            name = GetString(metadataElement, "name");
            icon = ReadIconProperty(metadataElement, "icon");
        }

        return new ModMetadata
        {
            ModId = GetString(loader, "id"),
            DisplayName = name,
            Version = GetString(loader, "version"),
            IconPath = icon,
            Loader = LoaderType.Quilt,
        };
    }

    private static ModMetadata? ParseMcmodInfo(string text)
    {
        using var document = JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        var root = document.RootElement;

        JsonElement first;
        if (root.ValueKind == JsonValueKind.Array)
        {
            if (root.GetArrayLength() == 0)
            {
                return null;
            }

            first = root[0];
        }
        else if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("modList", out var modList) && modList.ValueKind == JsonValueKind.Array && modList.GetArrayLength() > 0)
        {
            first = modList[0];
        }
        else
        {
            return null;
        }

        if (first.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return new ModMetadata
        {
            ModId = GetString(first, "modid") ?? GetString(first, "modId"),
            DisplayName = GetString(first, "name"),
            Version = GetString(first, "version"),
            Description = GetString(first, "description"),
            IconPath = GetString(first, "logoFile") ?? GetString(first, "logoFile"),
            Loader = LoaderType.Forge,
        };
    }

    private static ModMetadata? ParseToml(string text, string metadataFile)
    {
        var document = TomlLiteDocument.Parse(text);
        var mods = document.GetArrayTables("mods");
        var first = mods.Count > 0 ? mods[0] : null;

        var metadata = new ModMetadata
        {
            ModId = TomlLiteDocument.GetValue(first, "modId") ?? TomlLiteDocument.GetValue(first, "modid"),
            DisplayName = TomlLiteDocument.GetValue(first, "displayName"),
            Version = TomlLiteDocument.GetValue(first, "version"),
            IconPath = TomlLiteDocument.GetValue(first, "logoFile"),
            Description = TomlLiteDocument.GetValue(first, "description"),
            Loader = metadataFile.Contains("neoforge", StringComparison.OrdinalIgnoreCase) ? LoaderType.NeoForge : LoaderType.Forge,
        };

        if (metadata.ModId is null && metadata.DisplayName is null)
        {
            return null;
        }

        return metadata;
    }

    private static string? ReadIconProperty(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var property))
        {
            return null;
        }

        if (property.ValueKind == JsonValueKind.String)
        {
            var value = property.GetString();
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }

        if (property.ValueKind == JsonValueKind.Object)
        {
            // fabric.mod.json 的 icon 可以是 {"128": "assets/icon_128.png"}，取尺寸最大的那个
            string? best = null;
            var bestSize = -1;
            foreach (var candidate in property.EnumerateObject())
            {
                if (candidate.Value.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                var path = candidate.Value.GetString();
                if (string.IsNullOrWhiteSpace(path))
                {
                    continue;
                }

                var size = int.TryParse(candidate.Name, out var parsed) ? parsed : 0;
                if (size > bestSize)
                {
                    bestSize = size;
                    best = path;
                }
            }

            return best;
        }

        return null;
    }

    private static string? GetString(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var property))
        {
            return null;
        }

        var value = property.ValueKind switch
        {
            JsonValueKind.String => property.GetString(),
            JsonValueKind.Number => property.GetRawText(),
            _ => null,
        };

        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private static string ReadAllText(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }
}

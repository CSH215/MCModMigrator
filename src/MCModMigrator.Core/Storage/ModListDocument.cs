using System.Text;
using System.Text.Json;
using MCModMigrator.Core.Minecraft;
using MCModMigrator.Core.Mods;

namespace MCModMigrator.Core.Storage;

/// <summary>MOD 名单里的一条。</summary>
public sealed class ModListEntry
{
    public required string FileName { get; init; }

    public string Sha1 { get; init; } = string.Empty;

    public string? ModId { get; init; }

    public string? Name { get; init; }

    public string? Version { get; init; }

    public string? Loader { get; init; }

    public long Size { get; init; }
}

/// <summary>
/// 导出的 MOD 名单（<c>modlist.json</c>）。既能给人看，也能被再次导入用于下次迁移。
/// </summary>
public sealed class ModListDocument
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    public DateTimeOffset GeneratedAt { get; init; } = DateTimeOffset.Now;

    public string? MinecraftRoot { get; init; }

    public string? VersionId { get; init; }

    public string? MinecraftVersion { get; init; }

    public string? Loader { get; init; }

    public string? LoaderVersion { get; init; }

    public List<ModListEntry> Mods { get; init; } = new();

    public static ModListDocument FromLocalMods(string minecraftRoot, GameVersion version, IEnumerable<LocalMod> mods)
    {
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(mods);

        return new ModListDocument
        {
            MinecraftRoot = minecraftRoot,
            VersionId = version.Id,
            MinecraftVersion = version.MinecraftVersion,
            Loader = version.Loader.ToModrinthLoader() ?? version.Loader.ToDisplayName(),
            LoaderVersion = version.LoaderVersion,
            Mods = mods.Select(static m => new ModListEntry
            {
                FileName = m.FileName,
                Sha1 = m.Sha1,
                ModId = m.ModId,
                Name = m.DisplayName,
                Version = m.Version,
                Loader = m.DeclaredLoader?.ToModrinthLoader() ?? m.DeclaredLoader?.ToDisplayName(),
                Size = m.FileSize,
            }).ToList(),
        };
    }

    public void SaveJson(string path)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        using var stream = File.Create(path);
        using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        Write(writer);
    }

    public void SaveCsv(string path)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        // UTF-8 带 BOM，否则别人用记事本/Excel 打开中文乱码
        using var writer = new StreamWriter(path, false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        writer.WriteLine("文件名,模组名,版本,加载器,sha1,大小(字节)");
        foreach (var mod in Mods)
        {
            writer.WriteLine(string.Join(',',
                EscapeCsv(mod.FileName),
                EscapeCsv(mod.Name ?? string.Empty),
                EscapeCsv(mod.Version ?? string.Empty),
                EscapeCsv(mod.Loader ?? string.Empty),
                EscapeCsv(mod.Sha1),
                mod.Size.ToString()));
        }
    }

    public static ModListDocument Load(string path)
    {
        using var stream = File.OpenRead(path);
        using var document = JsonDocument.Parse(stream, new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip,
        });

        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("modlist.json 格式不正确：根节点不是对象");
        }

        var result = new ModListDocument
        {
            SchemaVersion = root.TryGetProperty("schemaVersion", out var schema) && schema.TryGetInt32(out var schemaValue)
                ? schemaValue
                : CurrentSchemaVersion,
            MinecraftRoot = GetString(root, "minecraftRoot"),
            VersionId = GetString(root, "versionId"),
            MinecraftVersion = GetString(root, "minecraftVersion"),
            Loader = GetString(root, "loader"),
            LoaderVersion = GetString(root, "loaderVersion"),
        };

        if (root.TryGetProperty("generatedAt", out var generated) &&
            generated.ValueKind == JsonValueKind.String &&
            generated.TryGetDateTimeOffset(out var generatedAt))
        {
            result = new ModListDocument
            {
                SchemaVersion = result.SchemaVersion,
                GeneratedAt = generatedAt,
                MinecraftRoot = result.MinecraftRoot,
                VersionId = result.VersionId,
                MinecraftVersion = result.MinecraftVersion,
                Loader = result.Loader,
                LoaderVersion = result.LoaderVersion,
                Mods = result.Mods,
            };
        }

        if (root.TryGetProperty("mods", out var mods) && mods.ValueKind == JsonValueKind.Array)
        {
            foreach (var element in mods.EnumerateArray())
            {
                var fileName = GetString(element, "fileName");
                if (string.IsNullOrWhiteSpace(fileName))
                {
                    continue;
                }

                result.Mods.Add(new ModListEntry
                {
                    FileName = fileName!,
                    Sha1 = GetString(element, "sha1") ?? string.Empty,
                    ModId = GetString(element, "modId"),
                    Name = GetString(element, "name"),
                    Version = GetString(element, "version"),
                    Loader = GetString(element, "loader"),
                    Size = element.TryGetProperty("size", out var size) && size.TryGetInt64(out var sizeValue) ? sizeValue : 0,
                });
            }
        }

        return result;
    }

    private void Write(Utf8JsonWriter writer)
    {
        writer.WriteStartObject();
        writer.WriteNumber("schemaVersion", SchemaVersion);
        writer.WriteString("generatedAt", GeneratedAt);
        writer.WriteString("minecraftRoot", MinecraftRoot);
        writer.WriteString("versionId", VersionId);
        writer.WriteString("minecraftVersion", MinecraftVersion);
        writer.WriteString("loader", Loader);
        writer.WriteString("loaderVersion", LoaderVersion);
        writer.WriteStartArray("mods");
        foreach (var mod in Mods)
        {
            writer.WriteStartObject();
            writer.WriteString("fileName", mod.FileName);
            writer.WriteString("sha1", mod.Sha1);
            writer.WriteString("modId", mod.ModId);
            writer.WriteString("name", mod.Name);
            writer.WriteString("version", mod.Version);
            writer.WriteString("loader", mod.Loader);
            writer.WriteNumber("size", mod.Size);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static string EscapeCsv(string value)
    {
        if (value.Contains('"') || value.Contains(',') || value.Contains('\n') || value.Contains('\r'))
        {
            return '"' + value.Replace("\"", "\"\"") + '"';
        }

        return value;
    }

    private static string? GetString(JsonElement element, string name)
        => element.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;
}

using System.Text.Json;
using System.Text.RegularExpressions;

namespace MCModMigrator.Core.Minecraft;

/// <summary>版本 json 里本工具关心的字段。</summary>
public sealed class VersionJsonInfo
{
    public string Id { get; set; } = string.Empty;

    /// <summary>PCL 老写法：顶层 <c>clientVersion</c>。10 个版本里 9 个用它，最可靠。</summary>
    public string? ClientVersion { get; set; }

    /// <summary>PCL 新写法：<c>launcher.minecraftVersion</c>。</summary>
    public string? LauncherMinecraftVersion { get; set; }

    public string? InheritsFrom { get; set; }

    public string? MainClass { get; set; }

    /// <summary><c>jar</c> 字段只是 jar 指向，不是 MC 版本号，别拿来用。</summary>
    public string? Jar { get; set; }

    public List<string> LibraryNames { get; } = new();

    /// <summary>
    /// <c>arguments.game</c> 里的启动参数（也兼容老写法 <c>minecraftArguments</c>）。
    /// 加载器判定的第二信号源：NeoForge 的版本号在 <c>--fml.neoForgeVersion</c>，Forge 在 <c>--fml.forgeVersion</c>。
    /// </summary>
    public List<string> GameArguments { get; } = new();
}

/// <summary>
/// 只读版本 json。整份文件可能有 2000+ 行（PCL 生成的是原版 + 加载器完整合并后的独立 json），
/// 这里只抽需要的那几个字段。
/// </summary>
public static class VersionJsonReader
{
    private static readonly Regex MinecraftVersionPattern =
        new(@"^[0-9]+(\.[0-9]+){1,2}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>读取并解析版本 json；解析失败抛 <see cref="InvalidDataException"/>。</summary>
    public static VersionJsonInfo Read(string jsonPath)
    {
        try
        {
            using var stream = File.OpenRead(jsonPath);
            using var document = JsonDocument.Parse(stream, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
            });

            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidDataException("版本 json 根节点不是对象");
            }

            var info = new VersionJsonInfo
            {
                Id = GetString(root, "id") ?? Path.GetFileNameWithoutExtension(jsonPath),
                ClientVersion = GetString(root, "clientVersion"),
                InheritsFrom = GetString(root, "inheritsFrom"),
                MainClass = GetString(root, "mainClass"),
                Jar = GetString(root, "jar"),
            };

            if (root.TryGetProperty("launcher", out var launcher) && launcher.ValueKind == JsonValueKind.Object)
            {
                info.LauncherMinecraftVersion = GetString(launcher, "minecraftVersion");
            }

            if (root.TryGetProperty("libraries", out var libraries) && libraries.ValueKind == JsonValueKind.Array)
            {
                foreach (var library in libraries.EnumerateArray())
                {
                    if (library.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    var name = GetString(library, "name");
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        info.LibraryNames.Add(name);
                    }
                }
            }

            ReadGameArguments(root, info.GameArguments);

            return info;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"版本 json 格式错误：{ex.Message}", ex);
        }
    }

    /// <summary>尝试读取，失败返回 null（扫描时用，坏 json 不能中断整轮扫描）。</summary>
    public static VersionJsonInfo? TryRead(string jsonPath, out string? error)
    {
        try
        {
            error = null;
            return Read(jsonPath);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            error = ex.Message;
            return null;
        }
    }

    /// <summary>
    /// 判断一个字符串是否长得像原版 MC 版本号（<c>1.20</c> / <c>1.21.10</c> / <c>26.2</c>）。
    /// 仅用于「json 的 id 字段」和「inheritsFrom 父版本目录名」这两处兜底，绝不用来从版本文件夹名抠版本号。
    /// </summary>
    public static bool LooksLikeMinecraftVersion(string? value)
        => !string.IsNullOrWhiteSpace(value) && MinecraftVersionPattern.IsMatch(value.Trim());

    private static string? GetString(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var property) || property.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var value = property.GetString();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    /// <summary>抽 <c>arguments.game</c>（字符串或带 <c>value</c> 的条件对象）与老写法的 <c>minecraftArguments</c>。</summary>
    private static void ReadGameArguments(JsonElement root, List<string> target)
    {
        if (root.TryGetProperty("arguments", out var arguments) &&
            arguments.ValueKind == JsonValueKind.Object &&
            arguments.TryGetProperty("game", out var game) &&
            game.ValueKind == JsonValueKind.Array)
        {
            foreach (var element in game.EnumerateArray())
            {
                switch (element.ValueKind)
                {
                    case JsonValueKind.String:
                        var value = element.GetString();
                        if (!string.IsNullOrWhiteSpace(value))
                        {
                            target.Add(value);
                        }

                        break;

                    case JsonValueKind.Object when element.TryGetProperty("value", out var conditional):
                        if (conditional.ValueKind == JsonValueKind.String && conditional.GetString() is { Length: > 0 } single)
                        {
                            target.Add(single);
                        }
                        else if (conditional.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var item in conditional.EnumerateArray())
                            {
                                if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } multi)
                                {
                                    target.Add(multi);
                                }
                            }
                        }

                        break;
                }
            }
        }

        if (root.TryGetProperty("minecraftArguments", out var legacy) && legacy.ValueKind == JsonValueKind.String)
        {
            var text = legacy.GetString();
            if (!string.IsNullOrWhiteSpace(text))
            {
                target.AddRange(text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            }
        }
    }
}

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace MCModMigrator.Core.Minecraft;

/// <summary>
/// 扫 <c>.minecraft/versions/*/</c>，读每个 <c>&lt;id&gt;.json</c>，产出「版本名 / MC 版本 / 加载器 / 加载器版本」。
/// 只读，不写任何文件。
/// </summary>
public sealed class VersionScanner
{
    private readonly ILogger<VersionScanner> _logger;

    public VersionScanner(ILogger<VersionScanner>? logger = null)
    {
        _logger = logger ?? NullLogger<VersionScanner>.Instance;
    }

    public VersionScanResult Scan(string minecraftRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(minecraftRoot);

        var warnings = new List<string>();
        var versionsDir = Path.Combine(minecraftRoot, "versions");

        if (!Directory.Exists(versionsDir))
        {
            warnings.Add($"未找到 versions 目录：{versionsDir}");
            return new VersionScanResult(Array.Empty<GameVersion>(), warnings);
        }

        var result = new List<GameVersion>();

        foreach (var directory in Directory.EnumerateDirectories(versionsDir)
                     .OrderBy(static p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase))
        {
            var versionId = Path.GetFileName(directory);
            try
            {
                var gameVersion = ScanSingle(minecraftRoot, directory, versionId, warnings);
                if (gameVersion is not null)
                {
                    result.Add(gameVersion);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "扫描版本 {VersionId} 失败", versionId);
                warnings.Add($"跳过 {versionId}：{ex.Message}");
            }
        }

        _logger.LogInformation("扫描完成：{Count} 个版本，{Warnings} 条告警", result.Count, warnings.Count);
        return new VersionScanResult(result, warnings);
    }

    private GameVersion? ScanSingle(string minecraftRoot, string versionDirectory, string versionId, List<string> warnings)
    {
        var localWarnings = new List<string>();
        var jsonPath = FindVersionJson(versionDirectory, versionId);

        // 目录里没有 json（真实机器上就有这种残缺版本，如 "Society Sunlit Valley"）：
        // 不丢弃，照样列出来，让用户能看到它的 mods 目录并手动指定 MC 版本。
        if (jsonPath is null)
        {
            localWarnings.Add($"{versionId}：目录里没有版本 json，加载器与 MC 版本未知，需要手动指定");
            warnings.Add(localWarnings[0]);
            return new GameVersion
            {
                Id = versionId,
                DirectoryPath = versionDirectory,
                JsonPath = null,
                MinecraftVersion = null,
                Loader = LoaderType.Vanilla,
                LoaderVersion = null,
                ModsPath = ModsPathResolver.ResolveForRead(minecraftRoot, versionId),
                Warnings = localWarnings,
            };
        }

        var info = VersionJsonReader.TryRead(jsonPath, out var error);
        if (info is null)
        {
            localWarnings.Add($"{versionId}：版本 json 解析失败（{error}），加载器与 MC 版本未知");
            warnings.Add(localWarnings[0]);
            return new GameVersion
            {
                Id = versionId,
                DirectoryPath = versionDirectory,
                JsonPath = jsonPath,
                MinecraftVersion = null,
                Loader = LoaderType.Vanilla,
                LoaderVersion = null,
                ModsPath = ModsPathResolver.ResolveForRead(minecraftRoot, versionId),
                Warnings = localWarnings,
            };
        }

        var minecraftVersion = ResolveMinecraftVersion(minecraftRoot, info, new HashSet<string>(StringComparer.OrdinalIgnoreCase), localWarnings, 0);
        if (minecraftVersion is null)
        {
            localWarnings.Add($"{versionId}：读不到 MC 版本号，需要在界面上手动选择");
        }

        // 加载器判定要同时看库坐标、mainClass 和 arguments（NeoForge/Forge 的版本号只在 arguments 里）
        var detection = LoaderDetector.Detect(info.LibraryNames, info.MainClass, info.GameArguments);
        var modsPath = ModsPathResolver.ResolveForRead(minecraftRoot, versionId);

        warnings.AddRange(localWarnings);

        return new GameVersion
        {
            Id = versionId,
            DirectoryPath = versionDirectory,
            JsonPath = jsonPath,
            MinecraftVersion = minecraftVersion,
            Loader = detection.Loader,
            LoaderVersion = detection.LoaderVersion,
            InheritsFrom = info.InheritsFrom,
            ModsPath = modsPath,
            Warnings = localWarnings,
        };
    }

    /// <summary>
    /// MC 版本号取值优先级（★ 最容易写错的地方）：
    /// ① 顶层 <c>clientVersion</c>（PCL 老写法，最可靠）
    /// ② <c>launcher.minecraftVersion</c>（PCL 新写法）
    /// ③ <c>inheritsFrom</c> 指向的父版本（递归读父 json，标准启动器的写法）
    /// ④ json 的 <c>id</c> 字段本身长得像版本号（标准原版版本就是这样）
    /// ⑤ 都取不到 → 返回 null，让用户在界面上手选，不猜
    /// 绝不从版本文件夹名（"26.2-Fabric 0.19.3-友谊"、"你好，新蒸程！V1.7.2"）推断。
    /// </summary>
    public static string? ResolveMinecraftVersion(
        string minecraftRoot,
        VersionJsonInfo info,
        HashSet<string> visited,
        List<string>? warnings = null,
        int depth = 0)
    {
        if (!string.IsNullOrWhiteSpace(info.ClientVersion))
        {
            return info.ClientVersion.Trim();
        }

        if (!string.IsNullOrWhiteSpace(info.LauncherMinecraftVersion))
        {
            return info.LauncherMinecraftVersion.Trim();
        }

        if (!string.IsNullOrWhiteSpace(info.InheritsFrom) && depth < 8)
        {
            var parentId = info.InheritsFrom.Trim();
            if (visited.Add(parentId))
            {
                var parentDirectory = Path.Combine(minecraftRoot, "versions", parentId);
                var parentJson = Directory.Exists(parentDirectory) ? FindVersionJson(parentDirectory, parentId) : null;
                if (parentJson is not null)
                {
                    var parentInfo = VersionJsonReader.TryRead(parentJson, out var parentError);
                    if (parentInfo is not null)
                    {
                        var resolved = ResolveMinecraftVersion(minecraftRoot, parentInfo, visited, warnings, depth + 1);
                        if (resolved is not null)
                        {
                            return resolved;
                        }
                    }
                    else if (parentError is not null)
                    {
                        warnings?.Add($"{info.Id}：父版本 {parentId} 的 json 解析失败（{parentError}）");
                    }
                }

                // 父版本目录名兜底：标准启动器的原版版本目录名就是 MC 版本号
                if (VersionJsonReader.LooksLikeMinecraftVersion(parentId))
                {
                    return parentId;
                }
            }
        }

        if (VersionJsonReader.LooksLikeMinecraftVersion(info.Id))
        {
            return info.Id.Trim();
        }

        return null;
    }

    /// <summary>
    /// 找版本 json：优先 <c>&lt;id&gt;.json</c>，其次目录里任意一个 json（有些启动器会换个名字）。
    /// </summary>
    public static string? FindVersionJson(string versionDirectory, string versionId)
    {
        if (!Directory.Exists(versionDirectory))
        {
            return null;
        }

        var expected = Path.Combine(versionDirectory, versionId + ".json");
        if (File.Exists(expected))
        {
            return expected;
        }

        return Directory.EnumerateFiles(versionDirectory, "*.json", SearchOption.TopDirectoryOnly)
            .OrderBy(static p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
    }
}

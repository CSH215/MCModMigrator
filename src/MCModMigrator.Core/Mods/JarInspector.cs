using System.IO.Compression;
using MCModMigrator.Core.Util;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace MCModMigrator.Core.Mods;

/// <summary>
/// 读 jar：算 sha1 + 读元数据 + 抽图标。坏 jar 只标「无法解析」，绝不中断整轮扫描。
/// 只读文件，不写盘。
/// </summary>
public sealed class JarInspector
{
    private readonly ILogger<JarInspector> _logger;

    public JarInspector(ILogger<JarInspector>? logger = null)
    {
        _logger = logger ?? NullLogger<JarInspector>.Instance;
    }

    /// <summary>扫描一个目录下所有 <c>*.jar</c>（平铺，不含子目录）。</summary>
    public IReadOnlyList<LocalMod> InspectDirectory(string modsDirectory, IProgress<int>? progress = null, CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(modsDirectory))
        {
            return Array.Empty<LocalMod>();
        }

        var files = Directory.EnumerateFiles(modsDirectory, "*.jar", SearchOption.TopDirectoryOnly)
            .OrderBy(static p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase)
            .ToList();

        var result = new List<LocalMod>(files.Count);
        for (var i = 0; i < files.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            result.Add(Inspect(files[i]));
            progress?.Report(i + 1);
        }

        return result;
    }

    public LocalMod Inspect(string jarPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jarPath);

        long fileSize = 0;
        try
        {
            fileSize = new FileInfo(jarPath).Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "读文件大小失败：{Path}", jarPath);
        }

        var sha1 = string.Empty;
        try
        {
            sha1 = FileHash.ComputeSha1(jarPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "算 sha1 失败：{Path}", jarPath);
        }

        ModMetadata? metadata = null;
        byte[]? icon = null;
        string? error = null;

        try
        {
            using var archive = ZipFile.OpenRead(jarPath);
            metadata = ModMetadataReader.Read(archive);
            if (metadata is not null)
            {
                icon = ModMetadataReader.ReadIcon(archive, metadata.IconPath);
            }

            if (metadata is null)
            {
                error = "jar 内没有可识别的模组元数据";
            }
        }
        catch (InvalidDataException)
        {
            error = "不是有效的 jar/zip 文件";
        }
        catch (IOException ex)
        {
            error = $"读取失败：{ex.Message}";
        }
        catch (UnauthorizedAccessException)
        {
            error = "文件被占用或无权限读取";
        }

        if (error is not null)
        {
            _logger.LogWarning("解析 {File} 失败：{Error}", Path.GetFileName(jarPath), error);
        }

        return new LocalMod
        {
            FilePath = jarPath,
            FileSize = fileSize,
            Sha1 = sha1,
            ModId = metadata?.ModId,
            DisplayName = metadata?.DisplayName,
            Version = metadata?.Version,
            DeclaredLoader = metadata?.Loader,
            MetadataFile = metadata?.MetadataFile,
            IconEntryName = metadata?.IconPath,
            IconBytes = icon,
            IsParsed = metadata is not null,
            ParseError = error,
            LooksLikeLocalBuild = LooksLikeLocalBuild(Path.GetFileName(jarPath)),
        };
    }

    /// <summary>
    /// 判断文件名像不像「整合包作者本地编译 / 快照版」的 jar（Modrinth 上永远不会有同哈希文件）。
    /// 判据：名字带 <c>-local</c> / <c>snapshot</c>，或名字里没有任何数字（没有版本号）。
    /// </summary>
    public static bool LooksLikeLocalBuild(string fileName)
    {
        var name = Path.GetFileNameWithoutExtension(fileName);
        if (name.Length == 0)
        {
            return false;
        }

        if (name.Contains("-local", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("_local", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("snapshot", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return !name.Any(char.IsDigit);
    }
}

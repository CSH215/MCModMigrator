using MCModMigrator.Core.Minecraft;

namespace MCModMigrator.Core.Mods;

/// <summary>本地 <c>mods/</c> 目录里的一个 jar 及其元数据。</summary>
public sealed class LocalMod
{
    public required string FilePath { get; init; }

    public string FileName => Path.GetFileName(FilePath);

    public long FileSize { get; init; }

    /// <summary>jar 的 sha1（小写十六进制），Modrinth 反查的地基。</summary>
    public string Sha1 { get; init; } = string.Empty;

    public string? ModId { get; init; }

    /// <summary>元数据里声明的显示名；没有则退回文件名。</summary>
    public string? DisplayName { get; init; }

    public string? Version { get; init; }

    /// <summary>jar 内元数据文件声明的加载器（不是所在版本的加载器）。</summary>
    public LoaderType? DeclaredLoader { get; init; }

    /// <summary>命中的元数据文件名，例如 <c>fabric.mod.json</c>。</summary>
    public string? MetadataFile { get; init; }

    /// <summary>jar 内图标条目路径。</summary>
    public string? IconEntryName { get; init; }

    /// <summary>图标原始字节（没有则 null，界面用占位图）。</summary>
    public byte[]? IconBytes { get; init; }

    /// <summary>是否成功读到元数据。</summary>
    public bool IsParsed { get; init; }

    /// <summary>解析失败原因（坏 jar 标「无法解析」，不中断整轮扫描）。</summary>
    public string? ParseError { get; init; }

    /// <summary>文件名特征像整合包作者本地编译的 jar（<c>-local</c> / <c>snapshot</c> / 没有版本号）。</summary>
    public bool LooksLikeLocalBuild { get; init; }

    public string NameForDisplay =>
        !string.IsNullOrWhiteSpace(DisplayName)
            ? DisplayName!
            : Path.GetFileNameWithoutExtension(FileName);

    public string VersionDisplay => string.IsNullOrWhiteSpace(Version) ? "-" : Version!;

    public string LoaderDisplay => DeclaredLoader?.ToDisplayName() ?? "未知";

    public override string ToString() => $"{FileName} ({NameForDisplay} {VersionDisplay})";
}

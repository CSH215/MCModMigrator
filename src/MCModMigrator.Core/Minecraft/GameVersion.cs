namespace MCModMigrator.Core.Minecraft;

/// <summary>扫描出来的一个游戏版本（<c>.minecraft/versions/&lt;id&gt;</c>）。</summary>
public sealed class GameVersion
{
    /// <summary>版本目录名，仅用于显示，绝不用于推断 MC 版本号或加载器。</summary>
    public required string Id { get; init; }

    /// <summary>版本目录绝对路径。</summary>
    public required string DirectoryPath { get; init; }

    /// <summary>版本 json 路径（没找到则为 null）。</summary>
    public string? JsonPath { get; init; }

    /// <summary>MC 版本号，原样取自 json，不做任何规范化。null 表示取不到，需要用户手选。</summary>
    public string? MinecraftVersion { get; init; }

    public LoaderType Loader { get; init; } = LoaderType.Vanilla;

    /// <summary>加载器版本号，取自 <c>libraries[].name</c> 的第三段。</summary>
    public string? LoaderVersion { get; init; }

    /// <summary>标准启动器的继承字段，PCL 生成的完整 json 里通常为空。</summary>
    public string? InheritsFrom { get; init; }

    /// <summary>该版本的 mods 目录解析结果。</summary>
    public ModsPathResolution ModsPath { get; init; } = ModsPathResolution.None;

    /// <summary>扫描过程中的告警（坏 json、取不到版本号等）。</summary>
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();

    public string LoaderDisplay => Loader.ToDisplayName();

    public string MinecraftVersionDisplay => MinecraftVersion ?? "未知";

    public string LoaderVersionDisplay => string.IsNullOrWhiteSpace(LoaderVersion) ? "-" : LoaderVersion!;

    /// <summary>版本名 + MC 版本 + 加载器的单行摘要，用于报告和日志。</summary>
    public string Summary =>
        $"{Id} ({MinecraftVersionDisplay} / {LoaderDisplay}{(string.IsNullOrWhiteSpace(LoaderVersion) ? string.Empty : " " + LoaderVersion)})";

    public override string ToString() => Summary;
}

/// <summary><see cref="VersionScanner.Scan"/> 的结果。</summary>
public sealed record VersionScanResult(IReadOnlyList<GameVersion> Versions, IReadOnlyList<string> Warnings)
{
    public static readonly VersionScanResult Empty = new(Array.Empty<GameVersion>(), Array.Empty<string>());
}

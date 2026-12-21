using MCModMigrator.Core.Minecraft;

namespace MCModMigrator.Core.Migration;

/// <summary>匹配到的可下载文件。</summary>
public sealed class ResolvedDownload
{
    public required string VersionId { get; init; }

    public required string ProjectId { get; init; }

    public required string FileName { get; init; }

    public required string Url { get; init; }

    public string? Sha1 { get; init; }

    public long Size { get; init; }

    public string? VersionNumber { get; init; }

    public string? VersionType { get; init; }

    public string? ProjectTitle { get; set; }

    public override string ToString() => $"{ProjectTitle ?? ProjectId} {VersionNumber ?? VersionId} → {FileName}";
}

/// <summary>迁移计划里的一项。</summary>
public sealed class MigrationPlanItem
{
    /// <summary>源 jar 文件名（依赖项没有源文件，用远程文件名）。</summary>
    public required string SourceFileName { get; init; }

    public string Sha1 { get; init; } = string.Empty;

    public string? ModId { get; init; }

    public string? SourceDisplayName { get; init; }

    public string? SourceVersion { get; init; }

    public string? ProjectId { get; set; }

    public string? ProjectTitle { get; set; }

    public MigrationStatus Status { get; set; } = MigrationStatus.Failed;

    public string? Reason { get; set; }

    public ResolvedDownload? Resolved { get; set; }

    /// <summary>这一项是自动补齐的依赖（Fabric API / JEI / Architectury 这类）。</summary>
    public bool IsDependency { get; set; }

    /// <summary>界面上是否勾选（落盘前用户可逐项取消）。</summary>
    public bool Selected { get; set; } = true;

    /// <summary>目标 mods 里同一项目的旧 jar 路径，写入前改名 <c>.bak</c> 备份（不删除）。</summary>
    public string? ExistingConflictPath { get; set; }

    public string DisplayName =>
        !string.IsNullOrWhiteSpace(ProjectTitle) ? ProjectTitle! :
        !string.IsNullOrWhiteSpace(SourceDisplayName) ? SourceDisplayName! :
        SourceFileName;

    public string TargetFileName => Resolved?.FileName ?? SourceFileName;

    public string StatusDisplay => Status.ToDisplayName();

    public override string ToString() => $"{SourceFileName} → {StatusDisplay}";
}

/// <summary>
/// 迁移计划：核心产物。既是「要写哪些文件」的确认清单，也是导出 MOD 名单的依据。
/// </summary>
public sealed class MigrationPlan
{
    public required GameVersion Source { get; init; }

    public required GameVersion Target { get; init; }

    public required string TargetModsPath { get; init; }

    public List<MigrationPlanItem> Items { get; init; } = new();

    /// <summary>false 表示加载器不一致 / Modrinth 未收录该游戏版本等硬阻塞，只能导出名单。</summary>
    public bool CanDownload { get; set; } = true;

    public string? BlockingMessage { get; set; }

    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.Now;

    public IReadOnlyList<MigrationPlanItem> DownloadableItems =>
        Items.Where(static i => i.Status == MigrationStatus.Ready && i.Selected && i.Resolved is not null).ToList();

    public int CountOf(MigrationStatus status) => Items.Count(i => i.Status == status);

    public string Summary
    {
        get
        {
            var ready = CountOf(MigrationStatus.Ready);
            var dependencies = Items.Count(static i => i.IsDependency && i.Status == MigrationStatus.Ready);
            var already = CountOf(MigrationStatus.AlreadyPresent);
            var noAdaptation = CountOf(MigrationStatus.NoAdaptation);
            var localBuild = CountOf(MigrationStatus.LocalBuild);
            var unknown = CountOf(MigrationStatus.UnknownSource);
            var mismatch = CountOf(MigrationStatus.LoaderMismatch);
            var failed = CountOf(MigrationStatus.Failed);
            return $"可迁移 {ready}（其中依赖 {dependencies}）｜已存在 {already}｜无适配 {noAdaptation}｜本地构建 {localBuild}｜未知来源 {unknown}｜加载器不符 {mismatch}｜失败 {failed}";
        }
    }
}

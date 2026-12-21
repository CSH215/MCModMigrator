using System.Text;

namespace MCModMigrator.Core.Migration;

/// <summary>报告里的一条记录。</summary>
public sealed class ReportEntry
{
    public required string SourceFileName { get; init; }

    public string? TargetFileName { get; init; }

    public string? ProjectTitle { get; init; }

    public MigrationStatus Status { get; init; }

    public string Message { get; init; } = string.Empty;

    public string? TargetPath { get; init; }

    public bool IsDependency { get; init; }

    public string StatusDisplay => Status.ToDisplayName();

    public string StatusHint => string.IsNullOrWhiteSpace(Message) ? Status.ToUserHint() : Message;
}

/// <summary>执行结果报告：按状态分组统计，可导出。</summary>
public sealed class MigrationReport
{
    public DateTimeOffset StartedAt { get; set; }

    public DateTimeOffset FinishedAt { get; set; }

    public string TargetModsPath { get; set; } = string.Empty;

    /// <summary>计划里各状态的汇总（执行前的分类结果）。</summary>
    public string PlanSummary { get; set; } = string.Empty;

    public List<ReportEntry> Entries { get; set; } = new();

    public bool Canceled { get; set; }

    public string? FatalError { get; set; }

    public TimeSpan Duration => FinishedAt - StartedAt;

    public int WrittenCount => Entries.Count(static e => e.Status == MigrationStatus.Ready && e.TargetPath is not null);

    public IReadOnlyDictionary<MigrationStatus, int> Counts =>
        Entries.GroupBy(static e => e.Status).ToDictionary(static g => g.Key, static g => g.Count());

    public string ToTextSummary()
    {
        var builder = new StringBuilder();
        builder.AppendLine("===== MCModMigrator 迁移报告 =====");
        builder.AppendLine($"开始：{StartedAt:yyyy-MM-dd HH:mm:ss}");
        builder.AppendLine($"结束：{FinishedAt:yyyy-MM-dd HH:mm:ss}（耗时 {Duration.TotalSeconds:0.0} 秒）");
        builder.AppendLine($"目标 mods 目录：{TargetModsPath}");
        if (!string.IsNullOrWhiteSpace(PlanSummary))
        {
            builder.AppendLine($"计划统计：{PlanSummary}");
        }

        if (Canceled)
        {
            builder.AppendLine("状态：已被用户取消（暂存目录已清理）");
        }

        if (!string.IsNullOrWhiteSpace(FatalError))
        {
            builder.AppendLine($"致命错误：{FatalError}");
        }

        builder.AppendLine();
        builder.AppendLine($"成功写入：{WrittenCount} 个文件");
        foreach (var group in Entries.GroupBy(static e => e.Status).OrderBy(static g => g.Key))
        {
            builder.AppendLine($"  {group.Key.ToDisplayName()}：{group.Count()}");
        }

        foreach (var group in Entries.GroupBy(static e => e.Status).OrderBy(static g => g.Key))
        {
            builder.AppendLine();
            builder.AppendLine($"--- {group.Key.ToDisplayName()} ---");
            foreach (var entry in group)
            {
                var suffix = string.IsNullOrWhiteSpace(entry.Message) ? string.Empty : $" ｜ {entry.Message}";
                builder.AppendLine($"  {entry.SourceFileName}{suffix}");
            }
        }

        return builder.ToString();
    }
}

/// <summary>下载/写盘进度（供 <see cref="IProgress{T}"/> 回调）。</summary>
public sealed record MigrationProgress(int Completed, int Total, string CurrentFile, MigrationStatus Status, string? Message = null);

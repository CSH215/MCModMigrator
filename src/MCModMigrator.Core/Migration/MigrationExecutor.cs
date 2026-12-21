using System.Collections.Concurrent;
using MCModMigrator.Core.Sources;
using MCModMigrator.Core.Storage;
using MCModMigrator.Core.Util;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace MCModMigrator.Core.Migration;

/// <summary>
/// 执行迁移计划：并发下载到暂存目录 → 校验 sha1 → <c>File.Move</c> 原子提交。
/// 红线：写入面积只有「目标版本的 mods 目录」，且只新增；同名/同项目冲突一律把旧文件改名 <c>.bak</c>，绝不删除。
/// </summary>
public sealed class MigrationExecutor
{
    private readonly IModSource _source;
    private readonly ILogger<MigrationExecutor> _logger;
    private readonly string _stagingRoot;
    private readonly int _maxConcurrency;

    public MigrationExecutor(
        IModSource source,
        string? stagingRoot = null,
        int maxConcurrency = 8,
        ILogger<MigrationExecutor>? logger = null)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _stagingRoot = string.IsNullOrWhiteSpace(stagingRoot) ? AppPaths.StagingDirectory : stagingRoot!;
        _maxConcurrency = Math.Clamp(maxConcurrency, 1, 16);
        _logger = logger ?? NullLogger<MigrationExecutor>.Instance;
    }

    public async Task<MigrationReport> ExecuteAsync(
        MigrationPlan plan,
        IProgress<MigrationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);

        var report = new MigrationReport
        {
            StartedAt = DateTimeOffset.Now,
            TargetModsPath = plan.TargetModsPath,
            PlanSummary = plan.Summary,
        };

        var items = plan.DownloadableItems;
        if (items.Count == 0)
        {
            report.FinishedAt = DateTimeOffset.Now;
            report.Entries = BuildUnattemptedEntries(plan, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            return report;
        }

        var stagingDirectory = Path.Combine(_stagingRoot, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stagingDirectory);

        var entries = new ConcurrentBag<ReportEntry>();
        var completed = 0;

        try
        {
            // 只创建「目标版本的 mods 目录」，这是本工具唯一会创建的目录
            Directory.CreateDirectory(plan.TargetModsPath);

            using var semaphore = new SemaphoreSlim(_maxConcurrency);
            var tasks = new List<Task>(items.Count);

            for (var i = 0; i < items.Count; i++)
            {
                var index = i;
                var item = items[i];

                tasks.Add(Task.Run(async () =>
                {
                    await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
                    ReportEntry entry;
                    try
                    {
                        entry = await ProcessItemAsync(item, index, stagingDirectory, plan.TargetModsPath, cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        entry = CreateEntry(item, MigrationStatus.Failed, "已取消");
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "处理 {File} 时未预期的异常", item.SourceFileName);
                        entry = CreateEntry(item, MigrationStatus.Failed, $"未预期的异常：{ex.Message}");
                    }
                    finally
                    {
                        semaphore.Release();
                    }

                    entries.Add(entry);
                    var done = Interlocked.Increment(ref completed);
                    progress?.Report(new MigrationProgress(done, items.Count, entry.TargetFileName ?? item.SourceFileName, entry.Status, entry.Message));
                }, CancellationToken.None));
            }

            try
            {
                await Task.WhenAll(tasks).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                report.Canceled = true;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                report.Canceled = true;
            }
        }
        catch (OperationCanceledException)
        {
            report.Canceled = true;
        }
        catch (Exception ex)
        {
            report.FatalError = ex.Message;
            _logger.LogError(ex, "执行迁移失败");
        }
        finally
        {
            report.FinishedAt = DateTimeOffset.Now;

            // 计划里没勾选 / 不可下载的项也进报告，让用户看到全貌
            var attempted = new HashSet<string>(items.Select(static i => i.SourceFileName), StringComparer.OrdinalIgnoreCase);
            foreach (var entry in BuildUnattemptedEntries(plan, attempted))
            {
                entries.Add(entry);
            }

            report.Entries = entries
                .OrderBy(static e => e.Status)
                .ThenBy(static e => e.SourceFileName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            CleanupStaging(stagingDirectory);
        }

        _logger.LogInformation("迁移完成：写入 {Written} 个文件", report.WrittenCount);
        return report;
    }

    private async Task<ReportEntry> ProcessItemAsync(
        MigrationPlanItem item,
        int index,
        string stagingDirectory,
        string targetModsPath,
        CancellationToken cancellationToken)
    {
        var resolved = item.Resolved;
        if (resolved is null)
        {
            return CreateEntry(item, MigrationStatus.Failed, "计划项缺少下载信息");
        }

        var stagedPath = Path.Combine(stagingDirectory, $"{index:D3}_{SanitizeFileName(resolved.FileName)}");

        // ① 下载到暂存目录（不直接写目标目录，避免写一半留下半成品）
        try
        {
            await _source.DownloadFileAsync(
                new RemoteFile
                {
                    Url = resolved.Url,
                    FileName = resolved.FileName,
                    Sha1 = resolved.Sha1,
                    Size = resolved.Size,
                    IsPrimary = true,
                },
                stagedPath,
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            TryDelete(stagedPath);
            return CreateEntry(item, MigrationStatus.Failed, "已取消");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "下载 {File} 失败", resolved.FileName);
            TryDelete(stagedPath);
            return CreateEntry(item, MigrationStatus.Failed, $"下载失败：{ex.Message}");
        }

        // ② 校验 sha1
        if (!string.IsNullOrWhiteSpace(resolved.Sha1))
        {
            string actual;
            try
            {
                actual = await FileHash.ComputeSha1Async(stagedPath, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                TryDelete(stagedPath);
                return CreateEntry(item, MigrationStatus.Failed, $"校验失败（读不到下载的文件）：{ex.Message}");
            }

            if (!FileHash.Sha1Equals(actual, resolved.Sha1))
            {
                TryDelete(stagedPath);
                return CreateEntry(item, MigrationStatus.Failed, $"SHA-1 校验失败：期望 {resolved.Sha1}，实际 {actual}");
            }
        }

        // ③ 原子提交到目标 mods
        var targetPath = Path.Combine(targetModsPath, resolved.FileName);
        try
        {
            if (!string.IsNullOrWhiteSpace(item.ExistingConflictPath) &&
                File.Exists(item.ExistingConflictPath) &&
                !PathEquals(item.ExistingConflictPath, targetPath))
            {
                var backup = BackupExistingFile(item.ExistingConflictPath);
                _logger.LogInformation("同项目旧文件已备份：{From} → {To}", item.ExistingConflictPath, backup);
            }

            if (File.Exists(targetPath))
            {
                var sameFile = string.IsNullOrWhiteSpace(resolved.Sha1) ||
                               FileHash.Sha1Equals(FileHash.ComputeSha1(targetPath), resolved.Sha1);
                if (sameFile)
                {
                    TryDelete(stagedPath);
                    return CreateEntry(item, MigrationStatus.AlreadyPresent, "目标目录已有相同文件，跳过", targetPath);
                }

                var backup = BackupExistingFile(targetPath);
                _logger.LogInformation("同名文件已备份：{From} → {To}", targetPath, backup);
            }

            File.Move(stagedPath, targetPath);
            return CreateEntry(item, MigrationStatus.Ready, "已写入目标 mods", targetPath);
        }
        catch (Exception ex)
        {
            TryDelete(stagedPath);
            return CreateEntry(item, MigrationStatus.Failed, $"写入目标目录失败：{ex.Message}");
        }
    }

    /// <summary>改名备份，绝不删除。已有 <c>.bak</c> 就依次 <c>.bak2</c> / <c>.bak3</c>。</summary>
    public static string BackupExistingFile(string path)
    {
        var candidate = path + ".bak";
        var counter = 2;
        while (File.Exists(candidate))
        {
            candidate = $"{path}.bak{counter}";
            counter++;
        }

        File.Move(path, candidate);
        return candidate;
    }

    /// <summary>把「没被执行的计划项」也变成报告条目（用户取消勾选 / 无适配 / 本地构建等）。</summary>
    private static List<ReportEntry> BuildUnattemptedEntries(MigrationPlan plan, HashSet<string> attempted)
    {
        var result = new List<ReportEntry>();
        foreach (var item in plan.Items)
        {
            if (attempted.Contains(item.SourceFileName))
            {
                continue;
            }

            result.Add(new ReportEntry
            {
                SourceFileName = item.SourceFileName,
                TargetFileName = item.TargetFileName,
                ProjectTitle = item.ProjectTitle,
                Status = item.Status,
                Message = item.Status == MigrationStatus.Ready
                    ? "用户未勾选，已跳过"
                    : item.Reason ?? item.Status.ToUserHint(),
                IsDependency = item.IsDependency,
            });
        }

        return result;
    }

    private static ReportEntry CreateEntry(MigrationPlanItem item, MigrationStatus status, string message, string? targetPath = null) => new()
    {
        SourceFileName = item.SourceFileName,
        TargetFileName = item.TargetFileName,
        ProjectTitle = item.ProjectTitle,
        Status = status,
        Message = message,
        TargetPath = targetPath,
        IsDependency = item.IsDependency,
    };

    private static bool PathEquals(string left, string right)
    {
        try
        {
            return string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static string SanitizeFileName(string fileName)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = fileName.Select(c => invalid.Contains(c) ? '_' : c).ToArray();
        return new string(chars);
    }

    private void CleanupStaging(string stagingDirectory)
    {
        try
        {
            if (Directory.Exists(stagingDirectory))
            {
                Directory.Delete(stagingDirectory, recursive: true);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "清理暂存目录失败：{Path}", stagingDirectory);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception)
        {
            // 暂存目录最后会整体删掉，这里失败无所谓
        }
    }
}

using MCModMigrator.Core.Minecraft;
using MCModMigrator.Core.Mods;
using MCModMigrator.Core.Sources;
using MCModMigrator.Core.Util;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace MCModMigrator.Core.Migration;

/// <summary>
/// 生成迁移计划（纯逻辑，无写盘副作用）。
/// 主路径只有一步：<c>POST /version_files/update</c>，把「哈希 + 目标加载器 + 目标 MC 版本」一次喂进去。
/// 没出现在响应里的 hash 就是「无适配」，不自己比对版本数组。
/// </summary>
public sealed class MigrationPlanner
{
    private const int MaxDependencyDepth = 3;

    private readonly IModSource _source;
    private readonly ILogger<MigrationPlanner> _logger;

    public MigrationPlanner(IModSource source, ILogger<MigrationPlanner>? logger = null)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _logger = logger ?? NullLogger<MigrationPlanner>.Instance;
    }

    /// <summary>只匹配正式版（默认 false：新版本刚出时很多 MOD 只有 beta，全过滤掉会显得工具坏了）。</summary>
    public bool ReleaseOnly { get; set; }

    /// <summary>是否自动补齐 required 依赖（漏装 Fabric API / JEI 这类基础库，新版本直接起不来）。</summary>
    public bool ResolveDependencies { get; set; } = true;

    public async Task<MigrationPlan> CreatePlanAsync(
        GameVersion source,
        IReadOnlyList<LocalMod> localMods,
        GameVersion target,
        string targetModsPath,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(localMods);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetModsPath);

        var plan = new MigrationPlan
        {
            Source = source,
            Target = target,
            TargetModsPath = targetModsPath,
        };

        // ① 目标加载器判定
        var targetLoader = target.Loader.ToModrinthLoader();
        if (targetLoader is null)
        {
            plan.CanDownload = false;
            plan.BlockingMessage = $"目标版本 {target.Id} 是原版（没有模组加载器），无法自动迁移，只能导出名单。";
            AddAllAsUnmatched(plan, localMods, MigrationStatus.UnknownSource, "目标版本没有模组加载器");
            return plan;
        }

        if (string.IsNullOrWhiteSpace(target.MinecraftVersion))
        {
            plan.CanDownload = false;
            plan.BlockingMessage = $"读不到目标版本 {target.Id} 的 MC 版本号，请先在界面上手动选择 MC 版本。";
            AddAllAsUnmatched(plan, localMods, MigrationStatus.UnknownSource, "目标版本的 MC 版本号未知");
            return plan;
        }

        // ①-b 加载器比对：不一致就只能导出名单（方案 §5 第 7 步）
        if (source.Loader != target.Loader)
        {
            plan.CanDownload = false;
            plan.BlockingMessage =
                $"源版本加载器是 {source.Loader.ToDisplayName()}，目标版本是 {target.Loader.ToDisplayName()}，" +
                "两者不一致，MOD 无法直接复用，只能导出名单。";
            AddAllAsUnmatched(plan, localMods, MigrationStatus.UnknownSource, "源与目标的加载器不一致");
            return plan;
        }

        var targetGameVersion = target.MinecraftVersion!;

        // ② 坑 16：先确认 Modrinth 收录了目标 MC 版本，否则会全部「无适配」，看起来像工具坏了
        progress?.Report($"检查 Modrinth 是否收录游戏版本 {targetGameVersion}…");
        var knownGameVersions = await _source.GetGameVersionsAsync(cancellationToken).ConfigureAwait(false);
        if (knownGameVersions.Count > 0 && !knownGameVersions.Contains(targetGameVersion, StringComparer.OrdinalIgnoreCase))
        {
            plan.CanDownload = false;
            plan.BlockingMessage =
                $"Modrinth 尚未收录游戏版本 {targetGameVersion}，无法自动匹配（这不是 MOD 的问题，等 Modrinth 收录后再试）。";
            AddAllAsUnmatched(plan, localMods, MigrationStatus.NoAdaptation, $"Modrinth 未收录游戏版本 {targetGameVersion}");
            return plan;
        }

        // ③ 目标 mods 目录里已有的项目（already-present 判定）
        progress?.Report("检查目标 mods 目录里已有的 MOD…");
        var existingProjects = await MapExistingTargetProjectsAsync(targetModsPath, cancellationToken).ConfigureAwait(false);

        // ④ 一步匹配
        var hashes = localMods
            .Where(static m => !string.IsNullOrWhiteSpace(m.Sha1))
            .Select(static m => m.Sha1)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        progress?.Report($"正在 Modrinth 匹配 {hashes.Count} 个 MOD（目标 {targetGameVersion} / {target.Loader.ToDisplayName()}）…");
        var matches = hashes.Count > 0
            ? await _source.MatchHashesForTargetAsync(hashes, targetLoader, targetGameVersion, ReleaseOnly, cancellationToken).ConfigureAwait(false)
            : new Dictionary<string, RemoteVersion>(StringComparer.OrdinalIgnoreCase);

        // ⑤ 未命中的哈希做二次反查，用来区分「无适配 / 本地构建 / 未知来源 / 加载器不符」
        var lookupHashes = localMods
            .Where(m => !string.IsNullOrWhiteSpace(m.Sha1) && !matches.ContainsKey(m.Sha1))
            .Select(static m => m.Sha1)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var lookups = new Dictionary<string, RemoteVersion>(StringComparer.OrdinalIgnoreCase);
        if (lookupHashes.Count > 0)
        {
            progress?.Report($"反查 {lookupHashes.Count} 个未命中文件的项目归属…");
            var found = await _source.LookupHashesAsync(lookupHashes, cancellationToken).ConfigureAwait(false);
            foreach (var pair in found)
            {
                lookups[pair.Key] = pair.Value;
            }
        }

        // ⑥ 逐个归类
        var projectIds = new HashSet<string>(StringComparer.Ordinal);
        var dependencySeeds = new List<RemoteVersion>();

        foreach (var mod in localMods)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (string.IsNullOrWhiteSpace(mod.Sha1))
            {
                plan.Items.Add(CreateItem(mod, MigrationStatus.Failed, "无法计算文件哈希（文件被占用或读取失败）"));
                continue;
            }

            if (matches.TryGetValue(mod.Sha1, out var match))
            {
                var file = match.PrimaryFile;
                if (file is null)
                {
                    plan.Items.Add(CreateItem(mod, MigrationStatus.Failed, "匹配到的远程版本没有可下载文件"));
                    continue;
                }

                var item = CreateItem(mod, MigrationStatus.Ready, null);
                item.ProjectId = match.ProjectId;
                item.Resolved = new ResolvedDownload
                {
                    VersionId = match.Id,
                    ProjectId = match.ProjectId,
                    // 源文件名带「[中文名]」前缀的，把前缀带到新文件名上（方便在 mods 目录里认出来）
                    FileName = ModFileNamePrefix.Combine(mod.FileName, file.FileName),
                    Url = file.Url,
                    Sha1 = file.Sha1,
                    Size = file.Size,
                    VersionNumber = match.VersionNumber,
                    VersionType = match.VersionType,
                };

                if (!string.IsNullOrEmpty(match.ProjectId))
                {
                    projectIds.Add(match.ProjectId);
                }

                if (existingProjects.TryGetValue(match.ProjectId, out var conflictPath))
                {
                    item.Status = MigrationStatus.AlreadyPresent;
                    item.ExistingConflictPath = conflictPath;
                    item.Selected = false;
                    item.Reason = $"目标 mods 已有同一项目：{Path.GetFileName(conflictPath)}（勾选则把旧文件改名 .bak 后写入新版本）";
                }
                else
                {
                    dependencySeeds.Add(match);
                }

                plan.Items.Add(item);
                continue;
            }

            if (lookups.TryGetValue(mod.Sha1, out var known))
            {
                if (!string.IsNullOrEmpty(known.ProjectId))
                {
                    projectIds.Add(known.ProjectId);
                }

                if (known.Loaders.Count > 0 && !known.Loaders.Contains(targetLoader, StringComparer.OrdinalIgnoreCase))
                {
                    var mismatchItem = CreateItem(mod, MigrationStatus.LoaderMismatch, null);
                    mismatchItem.ProjectId = known.ProjectId;
                    mismatchItem.Reason =
                        $"该 jar 的加载器是 {string.Join("/", known.Loaders)}，与目标加载器 {targetLoader} 不符，疑似放错目录";
                    plan.Items.Add(mismatchItem);
                }
                else
                {
                    var noAdaptItem = CreateItem(mod, MigrationStatus.NoAdaptation, null);
                    noAdaptItem.ProjectId = known.ProjectId;
                    noAdaptItem.Reason = $"Modrinth 上该项目没有适配 {targetGameVersion} + {targetLoader} 的版本";
                    plan.Items.Add(noAdaptItem);
                }

                continue;
            }

            if (mod.LooksLikeLocalBuild)
            {
                plan.Items.Add(CreateItem(mod, MigrationStatus.LocalBuild, "文件名像本地构建/快照版，Modrinth 上不存在同哈希文件"));
                continue;
            }

            plan.Items.Add(CreateItem(mod, MigrationStatus.UnknownSource, "哈希在 Modrinth 查不到，可能是 CurseForge 独占或私有修改版"));
        }

        // ⑦ 补项目标题
        if (projectIds.Count > 0)
        {
            progress?.Report($"读取 {projectIds.Count} 个项目信息…");
            try
            {
                var projects = await _source.GetProjectsAsync(projectIds.ToList(), cancellationToken).ConfigureAwait(false);
                foreach (var item in plan.Items)
                {
                    if (item.ProjectId is not null && projects.TryGetValue(item.ProjectId, out var project))
                    {
                        item.ProjectTitle = project.Title;
                        if (item.Resolved is not null)
                        {
                            item.Resolved.ProjectTitle = project.Title;
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is ModSourceException or HttpRequestException)
            {
                _logger.LogWarning(ex, "读取项目信息失败，报告里将只显示项目 id");
            }
        }

        // ⑧ 依赖补齐
        if (ResolveDependencies && dependencySeeds.Count > 0)
        {
            progress?.Report("补齐 required 依赖…");
            await ResolveDependenciesAsync(plan, dependencySeeds, targetLoader, targetGameVersion, projectIds, existingProjects, progress, cancellationToken).ConfigureAwait(false);
        }

        // ⑨ 排序：可迁移在最前
        plan.Items.Sort(static (a, b) =>
        {
            var statusCompare = StatusOrder(a.Status).CompareTo(StatusOrder(b.Status));
            return statusCompare != 0
                ? statusCompare
                : string.Compare(a.SourceFileName, b.SourceFileName, StringComparison.OrdinalIgnoreCase);
        });

        _logger.LogInformation("迁移计划生成：{Summary}", plan.Summary);
        return plan;
    }

    private async Task ResolveDependenciesAsync(
        MigrationPlan plan,
        IReadOnlyList<RemoteVersion> seeds,
        string targetLoader,
        string targetGameVersion,
        HashSet<string> knownProjectIds,
        IReadOnlyDictionary<string, string> existingProjects,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        var visitedVersions = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<(RemoteVersion Version, int Depth)>(seeds.Select(static s => (s, 0)));
        var versionCache = new Dictionary<string, RemoteVersion?>(StringComparer.Ordinal);
        var addedProjects = new HashSet<string>(knownProjectIds, StringComparer.Ordinal);

        while (queue.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (version, depth) = queue.Dequeue();
            if (depth >= MaxDependencyDepth || !visitedVersions.Add(version.Id))
            {
                continue;
            }

            foreach (var dependency in version.Dependencies)
            {
                if (dependency.Type != DependencyType.Required)
                {
                    continue;
                }

                if (dependency.ProjectId is not null && dependency.ProjectId == version.ProjectId)
                {
                    continue;
                }

                RemoteVersion? resolved = null;
                try
                {
                    resolved = await ResolveDependencyVersionAsync(dependency, targetLoader, targetGameVersion, versionCache, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is ModSourceException or HttpRequestException)
                {
                    _logger.LogWarning(ex, "解析依赖失败：{Dependency}", dependency);
                }

                if (resolved is null)
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(resolved.ProjectId) && !addedProjects.Add(resolved.ProjectId))
                {
                    continue;
                }

                var file = resolved.PrimaryFile;
                if (file is null)
                {
                    continue;
                }

                var item = new MigrationPlanItem
                {
                    SourceFileName = file.FileName,
                    IsDependency = true,
                    ProjectId = resolved.ProjectId,
                    Status = MigrationStatus.Ready,
                    Resolved = new ResolvedDownload
                    {
                        VersionId = resolved.Id,
                        ProjectId = resolved.ProjectId,
                        FileName = file.FileName,
                        Url = file.Url,
                        Sha1 = file.Sha1,
                        Size = file.Size,
                        VersionNumber = resolved.VersionNumber,
                        VersionType = resolved.VersionType,
                    },
                };

                if (!string.IsNullOrEmpty(resolved.ProjectId) && existingProjects.TryGetValue(resolved.ProjectId, out var conflictPath))
                {
                    item.Status = MigrationStatus.AlreadyPresent;
                    item.ExistingConflictPath = conflictPath;
                    item.Selected = false;
                    item.Reason = $"依赖 {Path.GetFileName(conflictPath)} 已存在于目标 mods";
                }
                else
                {
                    progress?.Report($"补齐依赖：{file.FileName}");
                    queue.Enqueue((resolved, depth + 1));
                }

                plan.Items.Add(item);
            }
        }
    }

    private async Task<RemoteVersion?> ResolveDependencyVersionAsync(
        RemoteDependency dependency,
        string targetLoader,
        string targetGameVersion,
        Dictionary<string, RemoteVersion?> cache,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrEmpty(dependency.VersionId))
        {
            if (cache.TryGetValue(dependency.VersionId, out var cached))
            {
                return cached;
            }

            var version = await _source.GetVersionAsync(dependency.VersionId, cancellationToken).ConfigureAwait(false);
            cache[dependency.VersionId] = version;
            return version;
        }

        if (string.IsNullOrEmpty(dependency.ProjectId))
        {
            return null;
        }

        var cacheKey = "project:" + dependency.ProjectId;
        if (cache.TryGetValue(cacheKey, out var cachedProjectVersion))
        {
            return cachedProjectVersion;
        }

        var versions = await _source
            .GetProjectVersionsAsync(dependency.ProjectId, targetLoader, targetGameVersion, cancellationToken)
            .ConfigureAwait(false);

        var best = versions
            .Where(static v => v.PrimaryFile is not null)
            .OrderByDescending(static v => string.Equals(v.VersionType, "release", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(static v => v.PublishedAt ?? DateTimeOffset.MinValue)
            .FirstOrDefault();

        cache[cacheKey] = best;
        return best;
    }

    /// <summary>把目标 mods 目录里已有 jar 反查成 project_id → 文件路径。</summary>
    private async Task<IReadOnlyDictionary<string, string>> MapExistingTargetProjectsAsync(string targetModsPath, CancellationToken cancellationToken)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!Directory.Exists(targetModsPath))
        {
            return map;
        }

        List<string> jars;
        try
        {
            jars = Directory.EnumerateFiles(targetModsPath, "*.jar", SearchOption.TopDirectoryOnly).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "枚举目标 mods 目录失败：{Path}", targetModsPath);
            return map;
        }

        if (jars.Count == 0)
        {
            return map;
        }

        var hashToPath = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var jar in jars)
        {
            try
            {
                var sha1 = FileHash.ComputeSha1(jar);
                if (!string.IsNullOrWhiteSpace(sha1))
                {
                    hashToPath[sha1] = jar;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "算目标目录 jar 哈希失败：{Path}", jar);
            }
        }

        if (hashToPath.Count == 0)
        {
            return map;
        }

        try
        {
            var found = await _source.LookupHashesAsync(hashToPath.Keys.ToList(), cancellationToken).ConfigureAwait(false);
            foreach (var pair in found)
            {
                if (!string.IsNullOrEmpty(pair.Value.ProjectId) && hashToPath.TryGetValue(pair.Key, out var path))
                {
                    map[pair.Value.ProjectId] = path;
                }
            }
        }
        catch (Exception ex) when (ex is ModSourceException or HttpRequestException)
        {
            _logger.LogWarning(ex, "反查目标目录已有 MOD 失败，already-present 判定不可用");
        }

        return map;
    }

    private static void AddAllAsUnmatched(MigrationPlan plan, IReadOnlyList<LocalMod> localMods, MigrationStatus status, string reason)
    {
        foreach (var mod in localMods)
        {
            var item = CreateItem(mod, status, reason);
            item.Selected = false;
            plan.Items.Add(item);
        }
    }

    private static MigrationPlanItem CreateItem(LocalMod mod, MigrationStatus status, string? reason) => new()
    {
        SourceFileName = mod.FileName,
        Sha1 = mod.Sha1,
        ModId = mod.ModId,
        SourceDisplayName = mod.DisplayName,
        SourceVersion = mod.Version,
        Status = status,
        Reason = reason,
        Selected = status == MigrationStatus.Ready,
    };

    private static int StatusOrder(MigrationStatus status) => status switch
    {
        MigrationStatus.Ready => 0,
        MigrationStatus.AlreadyPresent => 1,
        MigrationStatus.NoAdaptation => 2,
        MigrationStatus.LoaderMismatch => 3,
        MigrationStatus.LocalBuild => 4,
        MigrationStatus.UnknownSource => 5,
        _ => 6,
    };
}

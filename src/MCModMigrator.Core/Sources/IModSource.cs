namespace MCModMigrator.Core.Sources;

/// <summary>
/// 下载源适配器。目前只有一个实现（Modrinth，因为没有 CurseForge API Key）。
/// 保留接口是为了将来加源时不用改调用方。
/// </summary>
public interface IModSource
{
    string DisplayName { get; }

    /// <summary>拉取官方收录的游戏版本号列表（用于判断「目标 MC 版本 Modrinth 还没收录」）。</summary>
    Task<IReadOnlyCollection<string>> GetGameVersionsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 一步匹配（主路径）：给旧 jar 的 sha1 集合 + 目标加载器 + 目标 MC 版本，
    /// 返回「旧 sha1 → 该 MOD 在目标环境下应该换成哪个版本」。
    /// <b>没出现在返回字典里的 hash 就是「无适配」</b>，不要自己比对版本数组。
    /// </summary>
    Task<IReadOnlyDictionary<string, RemoteVersion>> MatchHashesForTargetAsync(
        IReadOnlyCollection<string> sha1Hashes,
        string loader,
        string gameVersion,
        bool releaseOnly = true,
        CancellationToken cancellationToken = default);

    /// <summary>只反查哈希属于哪个版本（不带加载器/版本过滤），用于区分「未知来源」和「无适配」。</summary>
    Task<IReadOnlyDictionary<string, RemoteVersion>> LookupHashesAsync(
        IReadOnlyCollection<string> sha1Hashes,
        CancellationToken cancellationToken = default);

    /// <summary>批量取项目信息。</summary>
    Task<IReadOnlyDictionary<string, RemoteProject>> GetProjectsAsync(
        IReadOnlyCollection<string> projectIds,
        CancellationToken cancellationToken = default);

    /// <summary>取单个版本（取依赖时用）。</summary>
    Task<RemoteVersion?> GetVersionAsync(string versionId, CancellationToken cancellationToken = default);

    /// <summary>查某个项目在指定加载器 / MC 版本下的版本列表（依赖只给了 project_id 时用）。</summary>
    Task<IReadOnlyList<RemoteVersion>> GetProjectVersionsAsync(
        string projectId,
        string? loader,
        string? gameVersion,
        CancellationToken cancellationToken = default);

    /// <summary>下载文件到指定路径（CDN 下载不受 API 限速约束）。</summary>
    Task DownloadFileAsync(RemoteFile file, string destinationPath, CancellationToken cancellationToken = default);
}

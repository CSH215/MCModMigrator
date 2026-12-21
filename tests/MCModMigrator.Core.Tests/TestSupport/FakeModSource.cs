using MCModMigrator.Core.Sources;

namespace MCModMigrator.Core.Tests.TestSupport;

/// <summary>假的下载源，用来把网络从单测里彻底摘掉。</summary>
internal sealed class FakeModSource : IModSource
{
    public string DisplayName => "Fake";

    public List<string> GameVersions { get; } = new() { "1.20.1", "1.21.1", "1.21.4" };

    /// <summary>一步匹配：旧 sha1 → 目标版本。</summary>
    public Dictionary<string, RemoteVersion> MatchResults { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>只反查哈希：旧 sha1 → 它属于哪个版本。</summary>
    public Dictionary<string, RemoteVersion> LookupResults { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, RemoteProject> Projects { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, RemoteVersion> VersionsById { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, List<RemoteVersion>> ProjectVersions { get; } = new(StringComparer.Ordinal);

    /// <summary>下载内容：url → 字节。</summary>
    public Dictionary<string, byte[]> Downloads { get; } = new(StringComparer.Ordinal);

    public List<string> FailedUrls { get; } = new();

    public List<string> DownloadedPaths { get; } = new();

    public List<string> MatchCalls { get; } = new();

    public Task<IReadOnlyCollection<string>> GetGameVersionsAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyCollection<string>>(GameVersions);

    public Task<IReadOnlyDictionary<string, RemoteVersion>> MatchHashesForTargetAsync(
        IReadOnlyCollection<string> sha1Hashes,
        string loader,
        string gameVersion,
        bool releaseOnly = true,
        CancellationToken cancellationToken = default)
    {
        MatchCalls.Add($"{loader}:{gameVersion}");
        var result = new Dictionary<string, RemoteVersion>(StringComparer.OrdinalIgnoreCase);
        foreach (var hash in sha1Hashes)
        {
            if (MatchResults.TryGetValue(hash, out var version))
            {
                result[hash] = version;
            }
        }

        return Task.FromResult<IReadOnlyDictionary<string, RemoteVersion>>(result);
    }

    public Task<IReadOnlyDictionary<string, RemoteVersion>> LookupHashesAsync(
        IReadOnlyCollection<string> sha1Hashes,
        CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<string, RemoteVersion>(StringComparer.OrdinalIgnoreCase);
        foreach (var hash in sha1Hashes)
        {
            if (LookupResults.TryGetValue(hash, out var version))
            {
                result[hash] = version;
            }
        }

        return Task.FromResult<IReadOnlyDictionary<string, RemoteVersion>>(result);
    }

    public Task<IReadOnlyDictionary<string, RemoteProject>> GetProjectsAsync(
        IReadOnlyCollection<string> projectIds,
        CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<string, RemoteProject>(StringComparer.Ordinal);
        foreach (var id in projectIds)
        {
            if (Projects.TryGetValue(id, out var project))
            {
                result[id] = project;
            }
        }

        return Task.FromResult<IReadOnlyDictionary<string, RemoteProject>>(result);
    }

    public Task<RemoteVersion?> GetVersionAsync(string versionId, CancellationToken cancellationToken = default)
        => Task.FromResult(VersionsById.TryGetValue(versionId, out var version) ? version : null);

    public Task<IReadOnlyList<RemoteVersion>> GetProjectVersionsAsync(
        string projectId,
        string? loader,
        string? gameVersion,
        CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<RemoteVersion>>(
            ProjectVersions.TryGetValue(projectId, out var versions) ? versions : new List<RemoteVersion>());

    public Task DownloadFileAsync(RemoteFile file, string destinationPath, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (FailedUrls.Contains(file.Url) || !Downloads.TryGetValue(file.Url, out var content))
        {
            throw new ModSourceException($"下载 {file.FileName} 失败：HTTP 404");
        }

        var directory = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllBytes(destinationPath, content);
        DownloadedPaths.Add(destinationPath);
        return Task.CompletedTask;
    }
}

/// <summary>构造远程对象的便捷方法。</summary>
internal static class RemoteFactory
{
    public static RemoteVersion Version(
        string id,
        string projectId,
        string fileName,
        string? sha1 = null,
        string versionNumber = "1.0.0",
        string versionType = "release",
        string[]? loaders = null,
        RemoteDependency[]? dependencies = null,
        string url = "https://cdn.modrinth.com/fake")
        => new()
        {
            Id = id,
            ProjectId = projectId,
            Name = fileName,
            VersionNumber = versionNumber,
            VersionType = versionType,
            PublishedAt = DateTimeOffset.Parse("2026-01-01T00:00:00Z"),
            GameVersions = new[] { "1.21.4" },
            Loaders = loaders ?? new[] { "fabric" },
            Files = new[]
            {
                new RemoteFile
                {
                    Url = $"{url}/{fileName}",
                    FileName = fileName,
                    Sha1 = sha1,
                    IsPrimary = true,
                    Size = 100,
                },
            },
            Dependencies = dependencies ?? Array.Empty<RemoteDependency>(),
        };
}

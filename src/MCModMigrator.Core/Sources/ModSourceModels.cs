namespace MCModMigrator.Core.Sources;

/// <summary>远程版本里的一个文件。</summary>
public sealed class RemoteFile
{
    public required string Url { get; init; }

    public required string FileName { get; init; }

    public string? Sha1 { get; init; }

    public string? Sha512 { get; init; }

    public long Size { get; init; }

    public bool IsPrimary { get; init; }

    public override string ToString() => $"{FileName} ({(IsPrimary ? "primary" : "secondary")})";
}

public enum DependencyType
{
    Unknown = 0,
    Required = 1,
    Optional = 2,
    Incompatible = 3,
    Embedded = 4,
}

/// <summary>远程版本声明的依赖。</summary>
public sealed class RemoteDependency
{
    public string? VersionId { get; init; }

    public string? ProjectId { get; init; }

    public DependencyType Type { get; init; } = DependencyType.Unknown;

    public override string ToString() => $"{Type}:{ProjectId ?? VersionId ?? "?"}";
}

/// <summary>远程版本（Modrinth 的 Version 对象）。</summary>
public sealed class RemoteVersion
{
    public required string Id { get; init; }

    public required string ProjectId { get; init; }

    public string? Name { get; init; }

    public string? VersionNumber { get; init; }

    /// <summary>release / beta / alpha。</summary>
    public string? VersionType { get; init; }

    public DateTimeOffset? PublishedAt { get; init; }

    public IReadOnlyList<string> GameVersions { get; init; } = Array.Empty<string>();

    public IReadOnlyList<string> Loaders { get; init; } = Array.Empty<string>();

    public IReadOnlyList<RemoteFile> Files { get; init; } = Array.Empty<RemoteFile>();

    public IReadOnlyList<RemoteDependency> Dependencies { get; init; } = Array.Empty<RemoteDependency>();

    /// <summary>只取 <c>primary: true</c> 的那个；没有 primary 就取第一个（坑 10）。</summary>
    public RemoteFile? PrimaryFile =>
        Files.FirstOrDefault(static f => f.IsPrimary) ?? Files.FirstOrDefault();

    public override string ToString() => $"{ProjectId}@{VersionNumber ?? Id}";
}

/// <summary>远程项目信息。</summary>
public sealed class RemoteProject
{
    public required string Id { get; init; }

    public string? Slug { get; init; }

    public string? Title { get; init; }

    public string? Description { get; init; }

    public string? IconUrl { get; init; }

    public IReadOnlyList<string> Loaders { get; init; } = Array.Empty<string>();

    public string? ClientSide { get; init; }

    public string? ServerSide { get; init; }

    public override string ToString() => Title ?? Slug ?? Id;
}

/// <summary>下载源异常，消息直接面向用户（中文，含哪一步失败）。</summary>
public sealed class ModSourceException : Exception
{
    public ModSourceException(string message) : base(message)
    {
    }

    public ModSourceException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

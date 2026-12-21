using System.Security.Cryptography;

namespace MCModMigrator.Core.Util;

/// <summary>文件哈希工具。Modrinth 用 sha1 / sha512 作为文件标识，sha1 是本工具的主路径。</summary>
public static class FileHash
{
    /// <summary>算文件 sha1（小写十六进制）。</summary>
    public static string ComputeSha1(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        return Convert.ToHexStringLower(SHA1.HashData(stream));
    }

    public static async Task<string> ComputeSha1Async(string filePath, CancellationToken cancellationToken = default)
    {
        await using var stream = File.OpenRead(filePath);
        var hash = await SHA1.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexStringLower(hash);
    }

    /// <summary>比较两个 sha1 是否相同（忽略大小写和空白）。</summary>
    public static bool Sha1Equals(string? left, string? right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
        {
            return false;
        }

        return string.Equals(left.Trim(), right.Trim(), StringComparison.OrdinalIgnoreCase);
    }
}

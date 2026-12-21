namespace MCModMigrator.Core.Minecraft;

/// <summary>mods 目录的归属类型。</summary>
public enum ModsPathKind
{
    /// <summary>没有 mods 目录。</summary>
    None = 0,

    /// <summary>版本隔离：<c>versions/&lt;id&gt;/mods</c>。</summary>
    Isolated = 1,

    /// <summary>未隔离：<c>.minecraft/mods</c>，多个版本共用。</summary>
    Shared = 2,
}

/// <summary>mods 目录解析结果。</summary>
public sealed record ModsPathResolution(string? Path, ModsPathKind Kind, string Description)
{
    public static readonly ModsPathResolution None = new(null, ModsPathKind.None, "该版本没有 mods 目录");

    public bool Exists => Path is not null && Directory.Exists(Path);
}

/// <summary>
/// 判定某个版本的 mods 目录在哪。
/// 坑 4/13：隔离判定错了就会把 MOD 下到玩家看不到的地方，所以读取和写入分开判定，
/// 写入时若命中共享目录必须由上层提示用户确认。
/// </summary>
public static class ModsPathResolver
{
    /// <summary>读 MOD 列表时用：优先版本隔离目录，其次共享目录。</summary>
    public static ModsPathResolution ResolveForRead(string minecraftRoot, string versionId)
    {
        var isolated = GetIsolatedModsPath(minecraftRoot, versionId);
        if (Directory.Exists(isolated))
        {
            return new ModsPathResolution(isolated, ModsPathKind.Isolated, "版本隔离目录");
        }

        var shared = GetSharedModsPath(minecraftRoot);
        if (Directory.Exists(shared))
        {
            return new ModsPathResolution(shared, ModsPathKind.Shared, "共享目录（该版本未开启版本隔离）");
        }

        return ModsPathResolution.None;
    }

    /// <summary>
    /// 写入时用：优先版本隔离目录（不存在则新建），但若该版本没有独立 mods 目录
    /// 而共享目录存在，则返回共享目录并由上层提示确认。
    /// </summary>
    public static ModsPathResolution ResolveForWrite(string minecraftRoot, string versionId)
    {
        var isolated = GetIsolatedModsPath(minecraftRoot, versionId);
        if (Directory.Exists(isolated))
        {
            return new ModsPathResolution(isolated, ModsPathKind.Isolated, "版本隔离目录");
        }

        var shared = GetSharedModsPath(minecraftRoot);
        if (Directory.Exists(shared))
        {
            return new ModsPathResolution(shared, ModsPathKind.Shared, "该版本没有独立 mods 目录，将写入共享目录 .minecraft\\mods（需确认）");
        }

        return new ModsPathResolution(isolated, ModsPathKind.Isolated, "将新建版本隔离的 mods 目录");
    }

    public static string GetIsolatedModsPath(string minecraftRoot, string versionId)
        => Path.Combine(minecraftRoot, "versions", versionId, "mods");

    public static string GetSharedModsPath(string minecraftRoot)
        => Path.Combine(minecraftRoot, "mods");
}

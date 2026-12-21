namespace MCModMigrator.Core.Minecraft;

/// <summary>
/// 模组加载器类型。判定只依据版本 json 里 <c>libraries[].name</c> 的 Maven 坐标，
/// 不去看 <c>libraries/</c> 目录里文件是否真实存在（用户可能删过库文件，读磁盘会误判成原版）。
/// </summary>
public enum LoaderType
{
    /// <summary>原版，或未识别到任何加载器。</summary>
    Vanilla = 0,
    Fabric = 1,
    Quilt = 2,
    Forge = 3,
    NeoForge = 4,
}

public static class LoaderTypeExtensions
{
    /// <summary>界面显示名。</summary>
    public static string ToDisplayName(this LoaderType loader) => loader switch
    {
        LoaderType.Fabric => "Fabric",
        LoaderType.Quilt => "Quilt",
        LoaderType.Forge => "Forge",
        LoaderType.NeoForge => "NeoForge",
        _ => "原版",
    };

    /// <summary>
    /// 传给 Modrinth 的 loader 标识。原版返回 null（原版没有任何 MOD 可迁移）。
    /// </summary>
    public static string? ToModrinthLoader(this LoaderType loader) => loader switch
    {
        LoaderType.Fabric => "fabric",
        LoaderType.Quilt => "quilt",
        LoaderType.Forge => "forge",
        LoaderType.NeoForge => "neoforge",
        _ => null,
    };
}

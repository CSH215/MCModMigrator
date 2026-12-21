namespace MCModMigrator.Core.Minecraft;

/// <summary>加载器判定结果。</summary>
public readonly record struct LoaderDetection(LoaderType Loader, string? LoaderVersion)
{
    public static readonly LoaderDetection Vanilla = new(LoaderType.Vanilla, null);
}

/// <summary>
/// 从版本 json 判定加载器。三个信号源，按可信度依次使用：
/// ① <c>libraries[].name</c> 的 Maven 坐标（<b>group 和 artifact 都要完全相等</b>）；
/// ② <c>arguments.game</c> 里的 <c>--fml.neoForgeVersion</c> / <c>--fml.forgeVersion</c> / <c>--launchTarget</c>；
/// ③ <c>mainClass</c> 兜底。
///
/// ★ 这两条是实测修正（方案原文只写了 ① 的坐标，实测发现不够）：
/// - NeoForge 1.21.1 的版本 json 里 <b>没有</b> <c>net.neoforged:neoforge</c> 这个库，
///   只有 <c>net.neoforged.fancymodloader:loader:4.0.41</c>，真正的 NeoForge 版本号在
///   <c>--fml.neoForgeVersion</c> 参数里。只按方案原文写会把 NeoForge 判成原版。
/// - Forge 1.20.1 的版本 json 里 <b>也没有</b> <c>net.minecraftforge:forge</c>，
///   只有 <c>net.minecraftforge:fmlloader:1.20.1-47.4.20</c>。
///   而 <c>net.minecraftforge:forgespi:7.0.1</c> 用「前缀包含」判断会被误当成 Forge 本体，
///   版本号还会读成 forgespi 的 7.0.1 —— 所以必须按 artifact 完全匹配。
///
/// 判定顺序本身有意义，写死不要调：NeoForge → Quilt → Forge → Fabric。
/// ① NeoForge 先于 Forge：NeoForge 从 Forge 分叉，早期版本 libraries 里可能残留 forge 条目；
/// ② Quilt 先于 Fabric：Quilt 的 json 里常同时出现 fabric-loader 相关库。
/// </summary>
public static class LoaderDetector
{
    private const string FabricGroup = "net.fabricmc";
    private const string FabricArtifact = "fabric-loader";

    private const string QuiltGroup = "org.quiltmc";
    private const string QuiltArtifact = "quilt-loader";

    private const string NeoForgeGroup = "net.neoforged";
    private const string NeoForgeArtifact = "neoforge";
    private const string NeoForgeLegacyArtifact = "forge";
    private const string NeoForgeFmlGroup = "net.neoforged.fancymodloader";
    private const string NeoForgeFmlArtifact = "loader";

    private const string ForgeGroup = "net.minecraftforge";
    private const string ForgeArtifact = "forge";
    private const string ForgeFmlArtifact = "fmlloader";

    /// <summary>只按库坐标判定（保留这个重载给单测和简单场景用）。</summary>
    public static LoaderDetection Detect(IEnumerable<string>? libraryNames)
        => Detect(libraryNames, null, null);

    public static LoaderDetection Detect(
        IEnumerable<string>? libraryNames,
        string? mainClass,
        IEnumerable<string>? gameArguments)
    {
        string? fabricLibrary = null;
        string? quiltLibrary = null;
        string? neoForgeLibrary = null;
        string? neoForgeLegacyLibrary = null;
        string? neoForgeFmlLibrary = null;
        string? forgeLibrary = null;
        string? forgeFmlLibrary = null;

        if (libraryNames is not null)
        {
            foreach (var name in libraryNames)
            {
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                if (fabricLibrary is null && HasArtifact(name, FabricGroup, FabricArtifact))
                {
                    fabricLibrary = name;
                }
                else if (quiltLibrary is null && HasArtifact(name, QuiltGroup, QuiltArtifact))
                {
                    quiltLibrary = name;
                }
                else if (neoForgeLibrary is null && HasArtifact(name, NeoForgeGroup, NeoForgeArtifact))
                {
                    neoForgeLibrary = name;
                }
                else if (neoForgeLegacyLibrary is null && HasArtifact(name, NeoForgeGroup, NeoForgeLegacyArtifact))
                {
                    neoForgeLegacyLibrary = name;
                }
                else if (neoForgeFmlLibrary is null && HasArtifact(name, NeoForgeFmlGroup, NeoForgeFmlArtifact))
                {
                    neoForgeFmlLibrary = name;
                }
                else if (forgeLibrary is null && HasArtifact(name, ForgeGroup, ForgeArtifact))
                {
                    forgeLibrary = name;
                }
                else if (forgeFmlLibrary is null && HasArtifact(name, ForgeGroup, ForgeFmlArtifact))
                {
                    forgeFmlLibrary = name;
                }
            }
        }

        var (neoForgeVersionArg, forgeVersionArg, launchTarget) = ReadArgumentSignals(gameArguments);

        // ① NeoForge
        if (neoForgeLibrary is not null)
        {
            return new LoaderDetection(LoaderType.NeoForge, ExtractVersion(neoForgeLibrary) ?? neoForgeVersionArg);
        }

        if (neoForgeLegacyLibrary is not null)
        {
            return new LoaderDetection(LoaderType.NeoForge, ExtractVersion(neoForgeLegacyLibrary) ?? neoForgeVersionArg);
        }

        if (neoForgeVersionArg is not null || neoForgeFmlLibrary is not null)
        {
            return new LoaderDetection(LoaderType.NeoForge, neoForgeVersionArg ?? ExtractVersion(neoForgeFmlLibrary));
        }

        if (IsNeoForgeLaunchTarget(launchTarget))
        {
            return new LoaderDetection(LoaderType.NeoForge, neoForgeVersionArg);
        }

        // ② Quilt
        if (quiltLibrary is not null)
        {
            return new LoaderDetection(LoaderType.Quilt, ExtractVersion(quiltLibrary));
        }

        // ③ Forge
        if (forgeLibrary is not null)
        {
            return new LoaderDetection(LoaderType.Forge, forgeVersionArg ?? NormalizeForgeVersion(ExtractVersion(forgeLibrary)));
        }

        if (forgeFmlLibrary is not null || forgeVersionArg is not null)
        {
            return new LoaderDetection(LoaderType.Forge, forgeVersionArg ?? NormalizeForgeVersion(ExtractVersion(forgeFmlLibrary)));
        }

        if (IsForgeLaunchTarget(launchTarget))
        {
            return new LoaderDetection(LoaderType.Forge, forgeVersionArg);
        }

        // ④ Fabric
        if (fabricLibrary is not null)
        {
            return new LoaderDetection(LoaderType.Fabric, ExtractVersion(fabricLibrary));
        }

        if (mainClass is not null && mainClass.Contains("fabricmc", StringComparison.OrdinalIgnoreCase))
        {
            return new LoaderDetection(LoaderType.Fabric, null);
        }

        return LoaderDetection.Vanilla;
    }

    /// <summary>Maven 坐标的 group 与 artifact 是否完全相等（<c>net.minecraftforge:forgespi</c> 不算 <c>forge</c>）。</summary>
    public static bool HasArtifact(string mavenCoordinate, string group, string artifact)
    {
        if (string.IsNullOrWhiteSpace(mavenCoordinate))
        {
            return false;
        }

        var parts = mavenCoordinate.Split(':');
        return parts.Length >= 2 &&
               string.Equals(parts[0].Trim(), group, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(parts[1].Trim(), artifact, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>从 Maven 坐标 <c>group:artifact:version[:classifier]</c> 取第三段作为加载器版本号。</summary>
    public static string? ExtractVersion(string? mavenCoordinate)
    {
        if (string.IsNullOrWhiteSpace(mavenCoordinate))
        {
            return null;
        }

        var parts = mavenCoordinate.Split(':');
        return parts.Length >= 3 && !string.IsNullOrWhiteSpace(parts[2]) ? parts[2].Trim() : null;
    }

    /// <summary><c>fmlloader</c> 的版本是 <c>1.20.1-47.4.20</c> 这种「MC 版本-Forge 版本」，只保留后半段。</summary>
    private static string? NormalizeForgeVersion(string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            return version;
        }

        var dashIndex = version.IndexOf('-');
        return dashIndex > 0 && dashIndex < version.Length - 1 ? version[(dashIndex + 1)..] : version;
    }

    private static (string? NeoForgeVersion, string? ForgeVersion, string? LaunchTarget) ReadArgumentSignals(IEnumerable<string>? gameArguments)
    {
        string? neoForgeVersion = null;
        string? forgeVersion = null;
        string? launchTarget = null;

        if (gameArguments is null)
        {
            return (null, null, null);
        }

        var arguments = gameArguments.ToList();
        for (var i = 0; i < arguments.Count; i++)
        {
            var argument = arguments[i];
            if (string.IsNullOrWhiteSpace(argument))
            {
                continue;
            }

            switch (argument.Trim())
            {
                case "--fml.neoForgeVersion" when i + 1 < arguments.Count:
                    neoForgeVersion = arguments[++i];
                    break;
                case "--fml.forgeVersion" when i + 1 < arguments.Count:
                    forgeVersion = arguments[++i];
                    break;
                case "--launchTarget" when i + 1 < arguments.Count:
                    launchTarget = arguments[++i];
                    break;
            }
        }

        return (neoForgeVersion, forgeVersion, launchTarget);
    }

    private static bool IsNeoForgeLaunchTarget(string? launchTarget)
        => launchTarget is not null && launchTarget.Contains("neoforge", StringComparison.OrdinalIgnoreCase);

    private static bool IsForgeLaunchTarget(string? launchTarget)
        => launchTarget is not null &&
           !launchTarget.Contains("neoforge", StringComparison.OrdinalIgnoreCase) &&
           launchTarget.Contains("forge", StringComparison.OrdinalIgnoreCase);
}

using MCModMigrator.Core.Minecraft;
using Xunit;

namespace MCModMigrator.Core.Tests;

/// <summary>
/// 加载器判定回归测试。样例全部取自真实机器上的版本 json（E:\MC\PCL2\.minecraft）。
/// </summary>
public class LoaderDetectorTests
{
    [Fact]
    public void Fabric_按库坐标判定并取版本号()
    {
        var detection = LoaderDetector.Detect(new[]
        {
            "net.fabricmc:intermediary:1.20",
            "net.fabricmc:fabric-loader:0.14.21",
        });

        Assert.Equal(LoaderType.Fabric, detection.Loader);
        Assert.Equal("0.14.21", detection.LoaderVersion);
    }

    /// <summary>
    /// 真实数据回归：NeoForge 1.21.1 的 json 里没有 net.neoforged:neoforge，
    /// 只有 net.neoforged.fancymodloader:loader，版本号在 --fml.neoForgeVersion。
    /// 按方案原文只匹配 net.neoforged:neoforge 会把 Mechanomania / 你好，新蒸程 判成原版。
    /// </summary>
    [Fact]
    public void NeoForge_只有fancymodloader时靠启动参数判定()
    {
        var detection = LoaderDetector.Detect(
            new[]
            {
                "net.neoforged.fancymodloader:earlydisplay:4.0.41",
                "net.neoforged.fancymodloader:loader:4.0.41",
                "net.neoforged:bus:8.0.5",
                "net.minecraftforge:srgutils:0.4.15",
            },
            "cpw.mods.bootstraplauncher.BootstrapLauncher",
            new[] { "--launchTarget", "forgeclient", "--fml.neoForgeVersion", "21.1.192", "--fml.mcVersion", "1.21.1" });

        Assert.Equal(LoaderType.NeoForge, detection.Loader);
        Assert.Equal("21.1.192", detection.LoaderVersion);
    }

    [Fact]
    public void NeoForge_优先于Forge判定()
    {
        var detection = LoaderDetector.Detect(new[]
        {
            "net.minecraftforge:forge:1.20.1-47.2.0",
            "net.neoforged:neoforge:21.1.80",
        });

        Assert.Equal(LoaderType.NeoForge, detection.Loader);
        Assert.Equal("21.1.80", detection.LoaderVersion);
    }

    /// <summary>
    /// 真实数据回归：Forge 1.20.1 的 json 里没有 net.minecraftforge:forge，
    /// 而 net.minecraftforge:forgespi:7.0.1 用前缀匹配会被误当成 Forge 本体（版本号会读成 7.0.1）。
    /// </summary>
    [Fact]
    public void Forge_靠fmlloader与启动参数判定_不能被forgespi骗到()
    {
        var detection = LoaderDetector.Detect(
            new[]
            {
                "net.minecraftforge:forgespi:7.0.1",
                "net.minecraftforge:fmlloader:1.20.1-47.4.20",
                "cpw.mods:bootstraplauncher:1.1.2",
            },
            "cpw.mods.bootstraplauncher.BootstrapLauncher",
            new[] { "--launchTarget", "forgeclient", "--fml.forgeVersion", "47.4.20", "--fml.mcVersion", "1.20.1" });

        Assert.Equal(LoaderType.Forge, detection.Loader);
        Assert.Equal("47.4.20", detection.LoaderVersion);
    }

    [Fact]
    public void Forgespi单独出现时不能判定成Forge()
    {
        var detection = LoaderDetector.Detect(new[] { "net.minecraftforge:forgespi:7.0.1" });
        Assert.Equal(LoaderType.Vanilla, detection.Loader);
    }

    [Fact]
    public void Quilt_优先于Fabric()
    {
        var detection = LoaderDetector.Detect(new[]
        {
            "org.quiltmc:quilt-loader:0.20.0",
            "net.fabricmc:fabric-loader:0.15.0",
        });

        Assert.Equal(LoaderType.Quilt, detection.Loader);
        Assert.Equal("0.20.0", detection.LoaderVersion);
    }

    [Fact]
    public void 原版_没有任何加载器库()
    {
        var detection = LoaderDetector.Detect(new[] { "com.mojang:brigadier:1.0.18" });
        Assert.Equal(LoaderType.Vanilla, detection.Loader);
        Assert.Null(detection.LoaderVersion);
    }

    [Fact]
    public void Fmlloader版本号去掉MC版本前缀()
    {
        var detection = LoaderDetector.Detect(new[] { "net.minecraftforge:fmlloader:1.20.1-47.4.20" });
        Assert.Equal(LoaderType.Forge, detection.Loader);
        Assert.Equal("47.4.20", detection.LoaderVersion);
    }

    [Fact]
    public void Fabric_兜底靠mainClass()
    {
        var detection = LoaderDetector.Detect(
            Array.Empty<string>(),
            "net.fabricmc.loader.impl.launch.knot.KnotClient",
            Array.Empty<string>());

        Assert.Equal(LoaderType.Fabric, detection.Loader);
    }

    [Theory]
    [InlineData("net.fabricmc:fabric-loader:0.14.21", "net.fabricmc", "fabric-loader", true)]
    [InlineData("net.minecraftforge:forgespi:7.0.1", "net.minecraftforge", "forge", false)]
    [InlineData("net.minecraftforge:forge:1.20.1-47.2.0:universal", "net.minecraftforge", "forge", true)]
    [InlineData("", "net.fabricmc", "fabric-loader", false)]
    public void HasArtifact_按坐标精确匹配(string coordinate, string group, string artifact, bool expected)
        => Assert.Equal(expected, LoaderDetector.HasArtifact(coordinate, group, artifact));
}

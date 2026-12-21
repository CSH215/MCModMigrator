using MCModMigrator.Core.Minecraft;
using MCModMigrator.Core.Tests.TestSupport;
using Xunit;

namespace MCModMigrator.Core.Tests;

public class VersionScannerTests
{
    private static readonly VersionScanner Scanner = new();

    [Fact]
    public void 从clientVersion取MC版本号()
    {
        using var workspace = new TempWorkspace();
        var root = workspace.CreateMinecraftRoot();
        workspace.CreateVersion(root, "26.2-Fabric 0.19.3-友谊", """
            {
              "id": "26.2-Fabric 0.19.3-友谊",
              "clientVersion": "26.2",
              "mainClass": "net.fabricmc.loader.impl.launch.knot.KnotClient",
              "libraries": [ { "name": "net.fabricmc:fabric-loader:0.19.3" } ]
            }
            """);

        var version = Assert.Single(Scanner.Scan(root).Versions);

        Assert.Equal("26.2", version.MinecraftVersion);
        Assert.Equal(LoaderType.Fabric, version.Loader);
        Assert.Equal("0.19.3", version.LoaderVersion);
        Assert.Equal(ModsPathKind.None, version.ModsPath.Kind);
    }

    [Fact]
    public void 从launcher_minecraftVersion取MC版本号()
    {
        using var workspace = new TempWorkspace();
        var root = workspace.CreateMinecraftRoot();
        workspace.CreateVersion(root, "26.3-fabric-0.20.1", """
            {
              "id": "26.3-fabric-0.20.1",
              "jar": "26.3-fabric-0.20.1",
              "launcher": { "minecraftVersion": "26.3" },
              "libraries": [ { "name": "net.fabricmc:fabric-loader:0.20.1" } ]
            }
            """);

        var version = Assert.Single(Scanner.Scan(root).Versions);

        Assert.Equal("26.3", version.MinecraftVersion);
        Assert.Equal(LoaderType.Fabric, version.Loader);
    }

    [Fact]
    public void 从inheritsFrom父版本取MC版本号()
    {
        using var workspace = new TempWorkspace();
        var root = workspace.CreateMinecraftRoot();

        workspace.CreateVersion(root, "1.21.4", """
            { "id": "1.21.4", "clientVersion": "1.21.4" }
            """);

        workspace.CreateVersion(root, "Horizon", """
            {
              "id": "Horizon",
              "inheritsFrom": "1.21.4",
              "libraries": [ { "name": "net.fabricmc:fabric-loader:0.16.10" } ]
            }
            """);

        var versions = Scanner.Scan(root).Versions;
        var horizon = versions.Single(v => v.Id == "Horizon");

        Assert.Equal("1.21.4", horizon.MinecraftVersion);
        Assert.Equal("1.21.4", horizon.InheritsFrom);
        Assert.Equal(LoaderType.Fabric, horizon.Loader);
    }

    [Fact]
    public void 没有json的残缺版本仍然列出来并给告警()
    {
        using var workspace = new TempWorkspace();
        var root = workspace.CreateMinecraftRoot();
        workspace.CreateVersion(root, "Society Sunlit Valley", null);

        var result = Scanner.Scan(root);
        var version = Assert.Single(result.Versions);

        Assert.Equal("Society Sunlit Valley", version.Id);
        Assert.Null(version.MinecraftVersion);
        Assert.NotEmpty(version.Warnings);
        Assert.NotEmpty(result.Warnings);
    }

    [Fact]
    public void 坏json不中断其他版本扫描()
    {
        using var workspace = new TempWorkspace();
        var root = workspace.CreateMinecraftRoot();
        workspace.CreateVersion(root, "好版本", """
            { "id": "好版本", "clientVersion": "1.20.1", "libraries": [ { "name": "net.minecraftforge:fmlloader:1.20.1-47.4.20" } ] }
            """);
        workspace.CreateVersion(root, "坏版本", "{ 这不是 json");

        var result = Scanner.Scan(root);

        Assert.Equal(2, result.Versions.Count);
        var broken = result.Versions.Single(v => v.Id == "坏版本");
        Assert.Null(broken.MinecraftVersion);
        Assert.NotEmpty(broken.Warnings);
    }

    [Fact]
    public void 版本隔离目录被识别()
    {
        using var workspace = new TempWorkspace();
        var root = workspace.CreateMinecraftRoot();
        workspace.CreateVersion(root, "Mechanomania", """
            {
              "id": "Mechanomania",
              "clientVersion": "1.21.1",
              "libraries": [ { "name": "net.neoforged.fancymodloader:loader:4.0.41" } ],
              "arguments": { "game": [ "--launchTarget", "forgeclient", "--fml.neoForgeVersion", "21.1.192" ] }
            }
            """, "a.jar", "b.jar");

        var version = Assert.Single(Scanner.Scan(root).Versions);

        Assert.Equal(LoaderType.NeoForge, version.Loader);
        Assert.Equal("21.1.192", version.LoaderVersion);
        Assert.Equal("1.21.1", version.MinecraftVersion);
        Assert.Equal(ModsPathKind.Isolated, version.ModsPath.Kind);
        Assert.NotNull(version.ModsPath.Path);
        Assert.Equal(2, Directory.GetFiles(version.ModsPath.Path!, "*.jar").Length);
    }

    [Fact]
    public void 版本目录名含中文与方括号也能扫()
    {
        using var workspace = new TempWorkspace();
        var root = workspace.CreateMinecraftRoot();
        workspace.CreateVersion(root, "1.21.10-Fabric 0.18.4-友谊【微软】", """
            {
              "id": "1.21.10-Fabric 0.18.4-友谊【微软】",
              "clientVersion": "1.21.10",
              "libraries": [ { "name": "net.fabricmc:fabric-loader:0.18.4" } ]
            }
            """);

        var version = Assert.Single(Scanner.Scan(root).Versions);

        Assert.Equal("1.21.10", version.MinecraftVersion);
        Assert.Equal("1.21.10-Fabric 0.18.4-友谊【微软】", version.Id);
    }

    [Fact]
    public void versions目录不存在时返回空并给告警()
    {
        using var workspace = new TempWorkspace();
        var result = Scanner.Scan(workspace.Root);

        Assert.Empty(result.Versions);
        Assert.NotEmpty(result.Warnings);
    }
}

using MCModMigrator.Core.Minecraft;
using MCModMigrator.Core.Mods;
using MCModMigrator.Core.Tests.TestSupport;
using MCModMigrator.Core.Util;
using Xunit;

namespace MCModMigrator.Core.Tests;

public class JarInspectorTests
{
    private static readonly JarInspector Inspector = new();

    [Fact]
    public void 读fabric_mod_json的名称版本图标()
    {
        using var workspace = new TempWorkspace();
        var jarPath = JarBuilder.CreateWithBinary(
            workspace.Combine("mods", "sodium-fabric-mc26.2-0.9.1.jar"),
            new[] { ("assets/sodium/icon.png", JarBuilder.TinyPng()) },
            ("fabric.mod.json", """
                { "id": "sodium", "name": "Sodium", "version": "0.9.1", "icon": "assets/sodium/icon.png" }
                """));

        var mod = Inspector.Inspect(jarPath);

        Assert.True(mod.IsParsed);
        Assert.Equal("sodium", mod.ModId);
        Assert.Equal("Sodium", mod.DisplayName);
        Assert.Equal("0.9.1", mod.Version);
        Assert.Equal(LoaderType.Fabric, mod.DeclaredLoader);
        Assert.Equal("fabric.mod.json", mod.MetadataFile);
        Assert.NotNull(mod.IconBytes);
        Assert.Equal("assets/sodium/icon.png", mod.IconEntryName);
        Assert.Equal(FileHash.ComputeSha1(jarPath), mod.Sha1);
    }

    [Fact]
    public void 读mods_toml并处理file_jarVersion占位符()
    {
        using var workspace = new TempWorkspace();
        var jarPath = JarBuilder.Create(
            workspace.Combine("mods", "jei-1.20.1-forge.jar"),
            ("META-INF/MANIFEST.MF", "Manifest-Version: 1.0\nImplementation-Version: 15.2.0.1\n"),
            ("META-INF/mods.toml", """
                modLoader="javafml"
                loaderVersion="[47,)"
                license="MIT"

                [[mods]]
                modId="jei"
                version="${file.jarVersion}"
                displayName="Just Enough Items"
                description='''
                多行描述第一行
                多行描述第二行，中间有个 = 号和 # 号
                '''
                logoFile="logo.png"

                [[dependencies.jei]]
                    modId="forge"
                    mandatory=true
                """));

        var mod = Inspector.Inspect(jarPath);

        Assert.True(mod.IsParsed);
        Assert.Equal("jei", mod.ModId);
        Assert.Equal("Just Enough Items", mod.DisplayName);
        // 占位符不能当真版本号，必须退回 MANIFEST.MF 的 Implementation-Version
        Assert.Equal("15.2.0.1", mod.Version);
        Assert.Equal(LoaderType.Forge, mod.DeclaredLoader);
        Assert.Equal("logo.png", mod.IconEntryName);
    }

    [Fact]
    public void 读neoforge_mods_toml()
    {
        using var workspace = new TempWorkspace();
        var jarPath = JarBuilder.Create(
            workspace.Combine("mods", "create-1.21.1-neoforge.jar"),
            ("META-INF/neoforge.mods.toml", """
                modLoader="javafml"
                loaderVersion="[4,)"

                [[mods]]
                modId="create"
                version="6.0.6"
                displayName="Create"
                """) );

        var mod = Inspector.Inspect(jarPath);

        Assert.Equal("create", mod.ModId);
        Assert.Equal("6.0.6", mod.Version);
        Assert.Equal(LoaderType.NeoForge, mod.DeclaredLoader);
    }

    [Fact]
    public void 读quilt_mod_json()
    {
        using var workspace = new TempWorkspace();
        var jarPath = JarBuilder.CreateWithBinary(
            workspace.Combine("mods", "qsl.jar"),
            new[] { ("icon.png", JarBuilder.TinyPng()) },
            ("quilt.mod.json", """
                { "quilt_loader": { "id": "qsl", "version": "1.0.0", "metadata": { "name": "Quilted", "icon": "icon.png" } } }
                """));

        var mod = Inspector.Inspect(jarPath);

        Assert.Equal("qsl", mod.ModId);
        Assert.Equal("Quilted", mod.DisplayName);
        Assert.Equal("1.0.0", mod.Version);
        Assert.Equal(LoaderType.Quilt, mod.DeclaredLoader);
        Assert.NotNull(mod.IconBytes);
    }

    [Fact]
    public void 读老Forge的mcmod_info()
    {
        using var workspace = new TempWorkspace();
        var jarPath = JarBuilder.Create(
            workspace.Combine("mods", "oldmod.jar"),
            ("mcmod.info", """
                [ { "modid": "oldmod", "name": "Old Mod", "version": "1.12.2-1.0", "logoFile": "logo.png" } ]
                """));

        var mod = Inspector.Inspect(jarPath);

        Assert.Equal("oldmod", mod.ModId);
        Assert.Equal("Old Mod", mod.DisplayName);
        Assert.Equal("1.12.2-1.0", mod.Version);
        Assert.Equal(LoaderType.Forge, mod.DeclaredLoader);
    }

    [Fact]
    public void 坏jar不抛异常只标无法解析()
    {
        using var workspace = new TempWorkspace();
        var path = workspace.Combine("mods", "broken.jar");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "这不是一个 zip");

        var mod = Inspector.Inspect(path);

        Assert.False(mod.IsParsed);
        Assert.NotNull(mod.ParseError);
        Assert.False(string.IsNullOrWhiteSpace(mod.Sha1));
    }

    [Fact]
    public void 没有元数据的jar也标无法解析()
    {
        using var workspace = new TempWorkspace();
        var jarPath = JarBuilder.Create(workspace.Combine("mods", "no-meta.jar"), ("a.txt", "hello"));

        var mod = Inspector.Inspect(jarPath);

        Assert.False(mod.IsParsed);
        Assert.Contains("元数据", mod.ParseError!);
    }

    [Theory]
    [InlineData("create-1.21.1-6.0.6-local.jar", true)]
    [InlineData("iris-neoforge-1.8.8-snapshot+mc1.21.1-local.jar", true)]
    [InlineData("sodium-neoforge-0.7.0-snapshot+mc1.21.1-local.jar", true)]
    [InlineData("Sodium.jar", true)]
    [InlineData("c6c-1.1.jar", false)]
    [InlineData("sodium-fabric-mc26.2-0.9.1.jar", false)]
    public void 本地构建特征识别(string fileName, bool expected)
        => Assert.Equal(expected, JarInspector.LooksLikeLocalBuild(fileName));

    [Fact]
    public void 扫描目录时按文件名排序且只认jar()
    {
        using var workspace = new TempWorkspace();
        var modsDirectory = workspace.Combine("mods");
        JarBuilder.Create(Path.Combine(modsDirectory, "b.jar"), ("fabric.mod.json", """{ "id": "b", "name": "B", "version": "1" }"""));
        JarBuilder.Create(Path.Combine(modsDirectory, "a.jar"), ("fabric.mod.json", """{ "id": "a", "name": "A", "version": "1" }"""));
        File.WriteAllText(Path.Combine(modsDirectory, "readme.txt"), "ignore me");

        var mods = Inspector.InspectDirectory(modsDirectory);

        Assert.Equal(2, mods.Count);
        Assert.Equal("a.jar", mods[0].FileName);
        Assert.Equal("b.jar", mods[1].FileName);
    }
}

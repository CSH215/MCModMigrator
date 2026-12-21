using MCModMigrator.Core.Minecraft;
using MCModMigrator.Core.Tests.TestSupport;
using Xunit;

namespace MCModMigrator.Core.Tests;

public class ModsPathResolverTests
{
    [Fact]
    public void 版本隔离目录存在时优先用它()
    {
        using var workspace = new TempWorkspace();
        var root = workspace.CreateMinecraftRoot();
        workspace.CreateVersion(root, "Mechanomania", null, "a.jar");

        var resolution = ModsPathResolver.ResolveForRead(root, "Mechanomania");

        Assert.Equal(ModsPathKind.Isolated, resolution.Kind);
        Assert.Equal(Path.Combine(root, "versions", "Mechanomania", "mods"), resolution.Path);
        Assert.True(resolution.Exists);
    }

    [Fact]
    public void 没有隔离目录时退回共享目录()
    {
        using var workspace = new TempWorkspace();
        var root = workspace.CreateMinecraftRoot();
        Directory.CreateDirectory(Path.Combine(root, "versions", "Vanilla"));
        Directory.CreateDirectory(Path.Combine(root, "mods"));

        var resolution = ModsPathResolver.ResolveForRead(root, "Vanilla");

        Assert.Equal(ModsPathKind.Shared, resolution.Kind);
        Assert.Equal(Path.Combine(root, "mods"), resolution.Path);
    }

    [Fact]
    public void 两边都没有时读为空写为新建隔离目录()
    {
        using var workspace = new TempWorkspace();
        var root = workspace.CreateMinecraftRoot();
        Directory.CreateDirectory(Path.Combine(root, "versions", "Only"));

        var read = ModsPathResolver.ResolveForRead(root, "Only");
        var write = ModsPathResolver.ResolveForWrite(root, "Only");

        Assert.Equal(ModsPathKind.None, read.Kind);
        Assert.Null(read.Path);
        Assert.Equal(ModsPathKind.Isolated, write.Kind);
        Assert.Equal(Path.Combine(root, "versions", "Only", "mods"), write.Path);
        Assert.Contains("新建", write.Description);
    }

    [Fact]
    public void 写入时命中共享目录必须标出需确认()
    {
        using var workspace = new TempWorkspace();
        var root = workspace.CreateMinecraftRoot();
        Directory.CreateDirectory(Path.Combine(root, "versions", "NoIsolation"));
        Directory.CreateDirectory(Path.Combine(root, "mods"));

        var write = ModsPathResolver.ResolveForWrite(root, "NoIsolation");

        Assert.Equal(ModsPathKind.Shared, write.Kind);
        Assert.Contains("需确认", write.Description);
    }
}

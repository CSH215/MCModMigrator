using MCModMigrator.Core.Minecraft;
using MCModMigrator.Core.Mods;
using MCModMigrator.Core.Storage;
using MCModMigrator.Core.Tests.TestSupport;
using Xunit;

namespace MCModMigrator.Core.Tests;

public class ModListIoTests
{
    [Fact]
    public void 导出json后能被重新读取()
    {
        using var workspace = new TempWorkspace();
        var version = new GameVersion
        {
            Id = "26.2-Fabric 0.19.3-友谊",
            DirectoryPath = workspace.Root,
            MinecraftVersion = "26.2",
            Loader = LoaderType.Fabric,
            LoaderVersion = "0.19.3",
        };

        var mods = new[]
        {
            new LocalMod
            {
                FilePath = workspace.Combine("mods", "[玉 🔍] Jade-mc26.2-Fabric-26.2.10.jar"),
                Sha1 = "abc123",
                ModId = "jade",
                DisplayName = "Jade",
                Version = "26.2.10",
                DeclaredLoader = LoaderType.Fabric,
                FileSize = 1024,
            },
        };

        var document = ModListDocument.FromLocalMods(workspace.Root, version, mods);
        var path = workspace.Combine("out", "modlist.json");
        document.SaveJson(path);

        var reloaded = ModListDocument.Load(path);

        Assert.Equal(ModListDocument.CurrentSchemaVersion, reloaded.SchemaVersion);
        Assert.Equal("26.2-Fabric 0.19.3-友谊", reloaded.VersionId);
        Assert.Equal("26.2", reloaded.MinecraftVersion);
        Assert.Equal("fabric", reloaded.Loader);
        var entry = Assert.Single(reloaded.Mods);
        Assert.Equal("[玉 🔍] Jade-mc26.2-Fabric-26.2.10.jar", entry.FileName);
        Assert.Equal("Jade", entry.Name);
        Assert.Equal("abc123", entry.Sha1);
        Assert.Equal(1024, entry.Size);
    }

    [Fact]
    public void 导出csv带BOM且中文不乱码()
    {
        using var workspace = new TempWorkspace();
        var version = new GameVersion
        {
            Id = "src",
            DirectoryPath = workspace.Root,
            MinecraftVersion = "1.20.1",
            Loader = LoaderType.Forge,
        };

        var mods = new[]
        {
            new LocalMod
            {
                FilePath = workspace.Combine("mods", "[钠] sodium.jar"),
                Sha1 = "deadbeef",
                DisplayName = "钠, 含逗号的名字",
                Version = "1.0",
                FileSize = 42,
            },
        };

        var document = ModListDocument.FromLocalMods(workspace.Root, version, mods);
        var path = workspace.Combine("modlist.csv");
        document.SaveCsv(path);

        var bytes = File.ReadAllBytes(path);
        Assert.Equal(0xEF, bytes[0]);
        Assert.Equal(0xBB, bytes[1]);
        Assert.Equal(0xBF, bytes[2]);

        var text = File.ReadAllText(path);
        Assert.Contains("文件名,模组名", text);
        Assert.Contains("\"钠, 含逗号的名字\"", text);
    }

    [Fact]
    public void 读取损坏的名单会抛出明确异常()
    {
        using var workspace = new TempWorkspace();
        var path = workspace.Combine("bad.json");
        File.WriteAllText(path, "{ 这不是 json");

        Assert.ThrowsAny<Exception>(() => ModListDocument.Load(path));
    }
}

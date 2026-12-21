using MCModMigrator.Core.Minecraft;
using MCModMigrator.Core.Migration;
using MCModMigrator.Core.Mods;
using MCModMigrator.Core.Sources;
using MCModMigrator.Core.Tests.TestSupport;
using MCModMigrator.Core.Util;
using Xunit;

namespace MCModMigrator.Core.Tests;

public class MigrationPlannerTests
{
    [Fact]
    public async Task 七态分类正确()
    {
        using var workspace = new TempWorkspace();
        var targetMods = workspace.Combine("target-mods");
        Directory.CreateDirectory(targetMods);

        var fake = new FakeModSource();
        var source = Version("src", "1.21.1", LoaderType.NeoForge);
        var target = Version("dst", "1.21.4", LoaderType.NeoForge);

        fake.MatchResults["h-ready"] = RemoteFactory.Version("v-ready", "proj-ready", "ready-1.21.4.jar", "sha-ready", loaders: new[] { "neoforge" });
        fake.MatchResults["h-existing"] = RemoteFactory.Version("v-existing", "proj-existing", "existing-1.21.4.jar", "sha-existing", loaders: new[] { "neoforge" });
        fake.LookupResults["h-mismatch"] = RemoteFactory.Version("v-mismatch", "proj-mismatch", "mismatch.jar", loaders: new[] { "forge" });
        fake.LookupResults["h-no-adapt"] = RemoteFactory.Version("v-no", "proj-no", "no-adapt.jar", loaders: new[] { "neoforge" });
        fake.Projects["proj-ready"] = new RemoteProject { Id = "proj-ready", Title = "Ready Mod" };

        // 目标 mods 里已经有一个同项目的 jar
        var existingJar = Path.Combine(targetMods, "existing-1.21.1.jar");
        File.WriteAllText(existingJar, "old content");
        fake.LookupResults[FileHash.ComputeSha1(existingJar)] = RemoteFactory.Version("v-old", "proj-existing", "existing-1.21.1.jar", loaders: new[] { "neoforge" });

        var mods = new[]
        {
            Mod("ready.jar", "h-ready"),
            Mod("existing.jar", "h-existing"),
            Mod("cloth-config-11.0.99-forge.jar", "h-mismatch"),
            Mod("no-adapt.jar", "h-no-adapt"),
            Mod("create-1.21.1-6.0.6-local.jar", "h-local", localBuild: true),
            Mod("unknown.jar", "h-unknown"),
            Mod("no-hash.jar", string.Empty),
        };

        var plan = await new MigrationPlanner(fake).CreatePlanAsync(source, mods, target, targetMods);

        Assert.True(plan.CanDownload);
        Assert.Null(plan.BlockingMessage);

        Assert.Equal(MigrationStatus.Ready, Item(plan, "ready.jar").Status);
        Assert.Equal("Ready Mod", Item(plan, "ready.jar").ProjectTitle);
        Assert.Equal("ready-1.21.4.jar", Item(plan, "ready.jar").TargetFileName);

        var existing = Item(plan, "existing.jar");
        Assert.Equal(MigrationStatus.AlreadyPresent, existing.Status);
        Assert.False(existing.Selected);
        Assert.Equal(existingJar, existing.ExistingConflictPath);

        Assert.Equal(MigrationStatus.LoaderMismatch, Item(plan, "cloth-config-11.0.99-forge.jar").Status);
        Assert.Equal(MigrationStatus.NoAdaptation, Item(plan, "no-adapt.jar").Status);
        Assert.Equal(MigrationStatus.LocalBuild, Item(plan, "create-1.21.1-6.0.6-local.jar").Status);
        Assert.Equal(MigrationStatus.UnknownSource, Item(plan, "unknown.jar").Status);
        Assert.Equal(MigrationStatus.Failed, Item(plan, "no-hash.jar").Status);

        // 目标加载器要按 neoforge 传给 Modrinth，不能传 forge
        Assert.Contains("neoforge:1.21.4", fake.MatchCalls);
    }

    [Fact]
    public async Task 中文名前缀带到目标文件名()
    {
        using var workspace = new TempWorkspace();
        var fake = new FakeModSource();
        var source = Version("src", "1.21.1", LoaderType.Fabric);
        var target = Version("dst", "1.21.4", LoaderType.Fabric);

        fake.MatchResults["h-sodium"] = RemoteFactory.Version(
            "v-sodium", "proj-sodium", "sodium-fabric-mc26.3-0.9.4.jar", "sha-sodium");

        var plan = await new MigrationPlanner(fake).CreatePlanAsync(
            source,
            new[] { Mod("[钠] sodium-fabric-mc26.2-0.9.1.jar", "h-sodium") },
            target,
            workspace.Combine("mods"));

        var item = Assert.Single(plan.Items);
        Assert.Equal(MigrationStatus.Ready, item.Status);
        Assert.Equal("[钠] sodium-fabric-mc26.3-0.9.4.jar", item.TargetFileName);
    }

    [Fact]
    public async Task 加载器不一致时只能导出()
    {
        using var workspace = new TempWorkspace();
        var fake = new FakeModSource();
        var source = Version("src", "1.20.1", LoaderType.Forge);
        var target = Version("dst", "1.21.4", LoaderType.NeoForge);

        var plan = await new MigrationPlanner(fake).CreatePlanAsync(
            source, new[] { Mod("a.jar", "h") }, target, workspace.Combine("mods"));

        Assert.False(plan.CanDownload);
        Assert.Contains("不一致", plan.BlockingMessage);
        Assert.Empty(fake.MatchCalls);
    }

    [Fact]
    public async Task Modrinth未收录目标游戏版本时直接提示()
    {
        using var workspace = new TempWorkspace();
        var fake = new FakeModSource();
        var source = Version("src", "1.21.1", LoaderType.Fabric);
        var target = Version("dst", "1.22", LoaderType.Fabric);

        var plan = await new MigrationPlanner(fake).CreatePlanAsync(
            source, new[] { Mod("a.jar", "h") }, target, workspace.Combine("mods"));

        Assert.False(plan.CanDownload);
        Assert.Contains("尚未收录", plan.BlockingMessage);
        Assert.Empty(fake.MatchCalls);
    }

    [Fact]
    public async Task 原版目标无法迁移()
    {
        using var workspace = new TempWorkspace();
        var fake = new FakeModSource();
        var source = Version("src", "1.21.1", LoaderType.Fabric);
        var target = Version("dst", "1.21.1", LoaderType.Vanilla);

        var plan = await new MigrationPlanner(fake).CreatePlanAsync(
            source, new[] { Mod("a.jar", "h") }, target, workspace.Combine("mods"));

        Assert.False(plan.CanDownload);
        Assert.Contains("原版", plan.BlockingMessage);
    }

    [Fact]
    public async Task required依赖被自动补齐_optional不补()
    {
        using var workspace = new TempWorkspace();
        var fake = new FakeModSource();
        var source = Version("src", "1.21.1", LoaderType.Fabric);
        var target = Version("dst", "1.21.4", LoaderType.Fabric);

        fake.MatchResults["h-main"] = RemoteFactory.Version(
            "v-main",
            "proj-main",
            "main-1.21.4.jar",
            "sha-main",
            dependencies: new[]
            {
                new RemoteDependency { VersionId = "v-api", Type = DependencyType.Required },
                new RemoteDependency { VersionId = "v-optional", Type = DependencyType.Optional },
            });

        fake.VersionsById["v-api"] = RemoteFactory.Version("v-api", "proj-api", "fabric-api-0.100.jar", "sha-api");
        fake.VersionsById["v-optional"] = RemoteFactory.Version("v-optional", "proj-opt", "optional.jar", "sha-opt");

        var plan = await new MigrationPlanner(fake).CreatePlanAsync(
            source, new[] { Mod("main.jar", "h-main") }, target, workspace.Combine("mods"));

        var dependency = plan.Items.Single(i => i.IsDependency);
        Assert.Equal(MigrationStatus.Ready, dependency.Status);
        Assert.Equal("fabric-api-0.100.jar", dependency.SourceFileName);
        Assert.Contains(dependency, plan.DownloadableItems);
        Assert.DoesNotContain(plan.Items, i => i.IsDependency && i.SourceFileName == "optional.jar");
    }

    [Fact]
    public async Task 依赖的依赖也会补齐但不会重复()
    {
        using var workspace = new TempWorkspace();
        var fake = new FakeModSource();
        var source = Version("src", "1.21.1", LoaderType.Fabric);
        var target = Version("dst", "1.21.4", LoaderType.Fabric);

        fake.MatchResults["h-main"] = RemoteFactory.Version(
            "v-main", "proj-main", "main.jar", "sha-main",
            dependencies: new[] { new RemoteDependency { VersionId = "v-arch", Type = DependencyType.Required } });

        fake.VersionsById["v-arch"] = RemoteFactory.Version(
            "v-arch", "proj-arch", "architectury.jar", "sha-arch",
            dependencies: new[] { new RemoteDependency { VersionId = "v-api", Type = DependencyType.Required } });

        fake.VersionsById["v-api"] = RemoteFactory.Version("v-api", "proj-api", "fabric-api.jar", "sha-api");

        var plan = await new MigrationPlanner(fake).CreatePlanAsync(
            source, new[] { Mod("main.jar", "h-main") }, target, workspace.Combine("mods"));

        var dependencies = plan.Items.Where(i => i.IsDependency).Select(i => i.SourceFileName).ToList();
        Assert.Contains("architectury.jar", dependencies);
        Assert.Contains("fabric-api.jar", dependencies);
        Assert.Equal(dependencies.Count, dependencies.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public async Task 计划摘要按状态分组统计()
    {
        using var workspace = new TempWorkspace();
        var fake = new FakeModSource();
        var source = Version("src", "1.21.1", LoaderType.Fabric);
        var target = Version("dst", "1.21.4", LoaderType.Fabric);
        fake.MatchResults["h1"] = RemoteFactory.Version("v1", "p1", "one.jar", "sha1");

        var plan = await new MigrationPlanner(fake).CreatePlanAsync(
            source,
            new[] { Mod("one.jar", "h1"), Mod("two.jar", "h2") },
            target,
            workspace.Combine("mods"));

        Assert.Contains("可迁移 1", plan.Summary);
        Assert.Contains("未知来源 1", plan.Summary);
        Assert.Equal(1, plan.CountOf(MigrationStatus.Ready));
    }

    private static GameVersion Version(string id, string minecraftVersion, LoaderType loader) => new()
    {
        Id = id,
        DirectoryPath = Path.Combine(Path.GetTempPath(), id),
        MinecraftVersion = minecraftVersion,
        Loader = loader,
        LoaderVersion = "1.0.0",
    };

    private static LocalMod Mod(string fileName, string sha1, bool localBuild = false) => new()
    {
        FilePath = Path.Combine(Path.GetTempPath(), "mods", fileName),
        Sha1 = sha1,
        DisplayName = Path.GetFileNameWithoutExtension(fileName),
        LooksLikeLocalBuild = localBuild,
    };

    private static MigrationPlanItem Item(MigrationPlan plan, string sourceFileName)
        => plan.Items.Single(i => string.Equals(i.SourceFileName, sourceFileName, StringComparison.Ordinal));
}

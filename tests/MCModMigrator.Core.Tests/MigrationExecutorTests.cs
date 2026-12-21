using System.Security.Cryptography;
using System.Text;
using MCModMigrator.Core.Minecraft;
using MCModMigrator.Core.Migration;
using MCModMigrator.Core.Tests.TestSupport;
using Xunit;

namespace MCModMigrator.Core.Tests;

public class MigrationExecutorTests
{
    [Fact]
    public async Task 下载校验后写入目标目录且清空暂存()
    {
        using var workspace = new TempWorkspace();
        var staging = workspace.Combine("staging");
        var targetMods = workspace.Combine("mods");

        var content = Encoding.UTF8.GetBytes("new mod content");
        var fake = new FakeModSource();
        fake.Downloads["https://cdn.modrinth.com/fake/sodium-1.21.4.jar"] = content;

        var plan = BuildPlan(targetMods);
        plan.Items.Add(ReadyItem("sodium-1.21.1.jar", "sodium-1.21.4.jar", Sha1Of(content)));

        var report = await new MigrationExecutor(fake, staging, maxConcurrency: 4).ExecuteAsync(plan);

        Assert.Equal(1, report.WrittenCount);
        Assert.Equal(content, await File.ReadAllBytesAsync(Path.Combine(targetMods, "sodium-1.21.4.jar")));
        Assert.Contains(fake.DownloadedPaths, path => path.StartsWith(staging, StringComparison.OrdinalIgnoreCase));
        Assert.Empty(Directory.GetDirectories(staging));
    }

    [Fact]
    public async Task 同名文件改名为bak而不是删除()
    {
        using var workspace = new TempWorkspace();
        var staging = workspace.Combine("staging");
        var targetMods = workspace.Combine("mods");
        Directory.CreateDirectory(targetMods);
        var targetFile = Path.Combine(targetMods, "sodium.jar");
        await File.WriteAllTextAsync(targetFile, "old content");

        var content = Encoding.UTF8.GetBytes("new content");
        var fake = new FakeModSource();
        fake.Downloads["https://cdn.modrinth.com/fake/sodium.jar"] = content;

        var plan = BuildPlan(targetMods);
        plan.Items.Add(ReadyItem("sodium-old.jar", "sodium.jar", Sha1Of(content)));

        var report = await new MigrationExecutor(fake, staging).ExecuteAsync(plan);

        Assert.Equal(1, report.WrittenCount);
        Assert.Equal(content, await File.ReadAllBytesAsync(targetFile));
        Assert.True(File.Exists(targetFile + ".bak"));
        Assert.Equal("old content", await File.ReadAllTextAsync(targetFile + ".bak"));
    }

    [Fact]
    public async Task 同项目旧文件被备份()
    {
        using var workspace = new TempWorkspace();
        var staging = workspace.Combine("staging");
        var targetMods = workspace.Combine("mods");
        Directory.CreateDirectory(targetMods);
        var conflictPath = Path.Combine(targetMods, "sodium-1.21.1.jar");
        await File.WriteAllTextAsync(conflictPath, "old version");

        var content = Encoding.UTF8.GetBytes("new version");
        var fake = new FakeModSource();
        fake.Downloads["https://cdn.modrinth.com/fake/sodium-1.21.4.jar"] = content;

        var plan = BuildPlan(targetMods);
        var item = ReadyItem("sodium-1.21.1.jar", "sodium-1.21.4.jar", Sha1Of(content));
        item.ExistingConflictPath = conflictPath;
        plan.Items.Add(item);

        await new MigrationExecutor(fake, staging).ExecuteAsync(plan);

        Assert.False(File.Exists(conflictPath));
        Assert.True(File.Exists(conflictPath + ".bak"));
        Assert.True(File.Exists(Path.Combine(targetMods, "sodium-1.21.4.jar")));
    }

    [Fact]
    public async Task sha1校验失败时不写入目标目录()
    {
        using var workspace = new TempWorkspace();
        var staging = workspace.Combine("staging");
        var targetMods = workspace.Combine("mods");

        var fake = new FakeModSource();
        fake.Downloads["https://cdn.modrinth.com/fake/bad.jar"] = Encoding.UTF8.GetBytes("actual content");

        var plan = BuildPlan(targetMods);
        plan.Items.Add(ReadyItem("bad-old.jar", "bad.jar", "0000000000000000000000000000000000000000"));

        var report = await new MigrationExecutor(fake, staging).ExecuteAsync(plan);

        Assert.Equal(0, report.WrittenCount);
        var entry = Assert.Single(report.Entries);
        Assert.Equal(MigrationStatus.Failed, entry.Status);
        Assert.Contains("SHA-1", entry.Message);
        Assert.False(File.Exists(Path.Combine(targetMods, "bad.jar")));
        Assert.Empty(Directory.GetDirectories(staging));
    }

    [Fact]
    public async Task 单个失败不影响其他项()
    {
        using var workspace = new TempWorkspace();
        var staging = workspace.Combine("staging");
        var targetMods = workspace.Combine("mods");

        var content = Encoding.UTF8.GetBytes("good content");
        var fake = new FakeModSource();
        fake.Downloads["https://cdn.modrinth.com/fake/good.jar"] = content;
        fake.FailedUrls.Add("https://cdn.modrinth.com/fake/broken.jar");

        var plan = BuildPlan(targetMods);
        plan.Items.Add(ReadyItem("good-old.jar", "good.jar", Sha1Of(content)));
        plan.Items.Add(ReadyItem("broken-old.jar", "broken.jar", null));

        var report = await new MigrationExecutor(fake, staging).ExecuteAsync(plan);

        Assert.Equal(1, report.WrittenCount);
        Assert.Equal(1, report.Entries.Count(e => e.Status == MigrationStatus.Failed));
        Assert.True(File.Exists(Path.Combine(targetMods, "good.jar")));
        Assert.False(File.Exists(Path.Combine(targetMods, "broken.jar")));
    }

    [Fact]
    public async Task 取消后不写任何文件且清理暂存()
    {
        using var workspace = new TempWorkspace();
        var staging = workspace.Combine("staging");
        var targetMods = workspace.Combine("mods");

        var content = Encoding.UTF8.GetBytes("content");
        var fake = new FakeModSource();
        fake.Downloads["https://cdn.modrinth.com/fake/a.jar"] = content;

        var plan = BuildPlan(targetMods);
        plan.Items.Add(ReadyItem("a-old.jar", "a.jar", Sha1Of(content)));

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var report = await new MigrationExecutor(fake, staging).ExecuteAsync(plan, null, cancellation.Token);

        Assert.True(report.Canceled);
        Assert.Equal(0, report.WrittenCount);
        Assert.False(File.Exists(Path.Combine(targetMods, "a.jar")));
        Assert.Empty(Directory.GetDirectories(staging));
    }

    [Fact]
    public async Task 没有可下载项时报告仍列出分类()
    {
        using var workspace = new TempWorkspace();
        var plan = BuildPlan(workspace.Combine("mods"));
        plan.Items.Add(new MigrationPlanItem
        {
            SourceFileName = "no-adapt.jar",
            Status = MigrationStatus.NoAdaptation,
            Selected = false,
            Reason = "没有适配目标版本的版本",
        });

        var report = await new MigrationExecutor(new FakeModSource(), workspace.Combine("staging")).ExecuteAsync(plan);

        Assert.Equal(0, report.WrittenCount);
        var entry = Assert.Single(report.Entries);
        Assert.Equal(MigrationStatus.NoAdaptation, entry.Status);
        Assert.Contains("没有适配", entry.Message);
        Assert.Contains("无适配", report.ToTextSummary());
    }

    private static MigrationPlan BuildPlan(string targetModsPath) => new()
    {
        Source = new GameVersion
        {
            Id = "src",
            DirectoryPath = Path.GetTempPath(),
            MinecraftVersion = "1.21.1",
            Loader = LoaderType.Fabric,
        },
        Target = new GameVersion
        {
            Id = "dst",
            DirectoryPath = Path.GetTempPath(),
            MinecraftVersion = "1.21.4",
            Loader = LoaderType.Fabric,
        },
        TargetModsPath = targetModsPath,
    };

    private static MigrationPlanItem ReadyItem(string sourceFileName, string targetFileName, string? sha1) => new()
    {
        SourceFileName = sourceFileName,
        Status = MigrationStatus.Ready,
        Selected = true,
        Resolved = new ResolvedDownload
        {
            VersionId = "v-" + targetFileName,
            ProjectId = "p-" + targetFileName,
            FileName = targetFileName,
            Url = "https://cdn.modrinth.com/fake/" + targetFileName,
            Sha1 = sha1,
            Size = 10,
        },
    };

    private static string Sha1Of(byte[] content) => Convert.ToHexStringLower(SHA1.HashData(content));
}

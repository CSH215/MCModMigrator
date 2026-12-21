using System.Text;
using MCModMigrator.Core.Logging;
using MCModMigrator.Core.Minecraft;
using MCModMigrator.Core.Migration;
using MCModMigrator.Core.Mods;
using MCModMigrator.Core.Sources;
using MCModMigrator.Core.Storage;
using Microsoft.Extensions.Logging;

namespace MCModMigrator.Cli;

/// <summary>
/// 命令行批量模式：方便在没有 UI 的情况下对着真实 .minecraft 调试 Core 层。
/// 用法见 <see cref="PrintUsage"/>。
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            PrintUsage();
            return args.Length == 0 ? 1 : 0;
        }

        AppPaths.EnsureDirectories();
        using var factory = LoggingSetup.Create(AppPaths.LogsDirectory, LogLevel.Information);
        var logger = factory.CreateLogger("Cli");

        try
        {
            var command = args[0].ToLowerInvariant();
            var rest = args.Skip(1).ToArray();

            return command switch
            {
                "scan" => RunScan(rest, factory),
                "list" => RunList(rest, factory),
                "export" => RunExport(rest, factory),
                "plan" => RunPlan(rest, factory),
                "migrate" => RunMigrate(rest, factory),
                "where" => RunWhere(rest),
                _ => Unknown(command),
            };
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "命令执行失败");
            Console.Error.WriteLine($"失败：{ex.Message}");
            return 2;
        }
    }

    private static int Unknown(string command)
    {
        Console.Error.WriteLine($"未知命令：{command}");
        PrintUsage();
        return 1;
    }

    private static int RunWhere(string[] args)
    {
        var settings = new SettingsStore().Load();
        var found = MinecraftLocator.Find(args.FirstOrDefault() ?? settings.MinecraftRoot, AppPaths.BaseDirectory);
        Console.WriteLine(found is null ? "没找到 .minecraft 目录，请手动指定。" : found);
        return found is null ? 1 : 0;
    }

    private static int RunScan(string[] args, SimpleLoggerFactory factory)
    {
        var root = ResolveRoot(args.FirstOrDefault());
        if (root is null)
        {
            return 1;
        }

        var scanner = new VersionScanner(factory.CreateLogger<VersionScanner>());
        var result = scanner.Scan(root);

        Console.WriteLine($"根目录：{root}");
        Console.WriteLine($"扫描到 {result.Versions.Count} 个版本：");
        Console.WriteLine($"{"版本名",-40} {"MC 版本",-10} {"加载器",-10} {"加载器版本",-14} {"MOD 数",-6} mods 位置");
        foreach (var version in result.Versions)
        {
            var modCount = version.ModsPath.Path is not null && Directory.Exists(version.ModsPath.Path)
                ? Directory.EnumerateFiles(version.ModsPath.Path, "*.jar").Count().ToString()
                : "-";
            Console.WriteLine($"{version.Id,-40} {version.MinecraftVersionDisplay,-10} {version.LoaderDisplay,-10} {version.LoaderVersionDisplay,-14} {modCount,-6} {version.ModsPath.Description}");
        }

        if (result.Warnings.Count > 0)
        {
            Console.WriteLine();
            Console.WriteLine("告警：");
            foreach (var warning in result.Warnings)
            {
                Console.WriteLine("  " + warning);
            }
        }

        return 0;
    }

    private static int RunList(string[] args, SimpleLoggerFactory factory)
    {
        if (args.Length < 2)
        {
            Console.Error.WriteLine("用法：list <minecraftRoot> <versionId>");
            return 1;
        }

        var version = FindVersion(args[0], args[1], factory);
        if (version is null)
        {
            return 1;
        }

        var mods = InspectMods(version, factory);
        PrintMods(version, mods);
        return 0;
    }

    private static int RunExport(string[] args, SimpleLoggerFactory factory)
    {
        if (args.Length < 2)
        {
            Console.Error.WriteLine("用法：export <minecraftRoot> <versionId> [输出目录]");
            return 1;
        }

        var version = FindVersion(args[0], args[1], factory);
        if (version is null)
        {
            return 1;
        }

        var mods = InspectMods(version, factory);
        var outputDirectory = args.Length > 2 ? args[2] : AppPaths.DefaultExportDirectory;
        var document = ModListDocument.FromLocalMods(args[0], version, mods);

        var jsonPath = Path.Combine(outputDirectory, $"modlist-{Sanitize(version.Id)}.json");
        var csvPath = Path.Combine(outputDirectory, $"modlist-{Sanitize(version.Id)}.csv");
        document.SaveJson(jsonPath);
        document.SaveCsv(csvPath);

        Console.WriteLine($"已导出 {mods.Count} 个 MOD：");
        Console.WriteLine("  " + jsonPath);
        Console.WriteLine("  " + csvPath);

        var reloaded = ModListDocument.Load(jsonPath);
        Console.WriteLine($"回读校验：{reloaded.Mods.Count} 条，版本 {reloaded.VersionId} / MC {reloaded.MinecraftVersion} / {reloaded.Loader}");
        return 0;
    }

    private static int RunPlan(string[] args, SimpleLoggerFactory factory)
    {
        if (args.Length < 3)
        {
            Console.Error.WriteLine("用法：plan <minecraftRoot> <源版本> <目标版本>");
            return 1;
        }

        var plan = BuildPlan(args[0], args[1], args[2], factory, out var source, out var mods);
        if (plan is null)
        {
            return 1;
        }

        Console.WriteLine($"源：{source!.Summary}");
        Console.WriteLine($"目标：{plan.Target.Summary}");
        Console.WriteLine($"目标 mods：{plan.TargetModsPath}");
        Console.WriteLine($"计划：{plan.Summary}");
        if (!string.IsNullOrWhiteSpace(plan.BlockingMessage))
        {
            Console.WriteLine($"阻塞：{plan.BlockingMessage}");
        }

        Console.WriteLine();
        Console.WriteLine($"{"状态",-10} {"源文件",-60} {"目标文件",-50} 说明");
        foreach (var item in plan.Items)
        {
            Console.WriteLine($"{item.StatusDisplay,-10} {Truncate(item.SourceFileName, 58),-60} {Truncate(item.TargetFileName, 48),-50} {item.Reason}");
        }

        return plan.CanDownload ? 0 : 1;
    }

    private static int RunMigrate(string[] args, SimpleLoggerFactory factory)
    {
        if (args.Length < 3)
        {
            Console.Error.WriteLine("用法：migrate <minecraftRoot> <源版本> <目标版本> --yes");
            return 1;
        }

        var autoConfirm = args.Any(static a => a.Equals("--yes", StringComparison.OrdinalIgnoreCase));
        var plan = BuildPlan(args[0], args[1], args[2], factory, out _, out _);
        if (plan is null)
        {
            return 1;
        }

        if (!plan.CanDownload)
        {
            Console.Error.WriteLine($"无法下载：{plan.BlockingMessage}");
            return 1;
        }

        var items = plan.DownloadableItems;
        Console.WriteLine($"计划：{plan.Summary}");
        Console.WriteLine($"将写入 {items.Count} 个文件到：{plan.TargetModsPath}");
        foreach (var item in items)
        {
            Console.WriteLine($"  {item.TargetFileName}  ← {item.DisplayName}");
        }

        if (!autoConfirm)
        {
            Console.Write("确认写入？（输入 y 继续）");
            var answer = Console.ReadLine();
            if (!string.Equals(answer?.Trim(), "y", StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine("已取消，未写入任何文件。");
                return 1;
            }
        }

        using var source = new ModrinthSource(new SettingsStore().Load().BuildUserAgent());
        var executor = new MigrationExecutor(source, maxConcurrency: 8, logger: factory.CreateLogger<MigrationExecutor>());
        var progress = new Progress<MigrationProgress>(p => Console.WriteLine($"  [{p.Completed}/{p.Total}] {p.Status.ToDisplayName()} {p.CurrentFile}"));
        var report = executor.ExecuteAsync(plan, progress).GetAwaiter().GetResult();

        Console.WriteLine();
        Console.WriteLine(report.ToTextSummary());
        var reportPath = Path.Combine(AppPaths.DefaultExportDirectory, $"report-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
        ReportExporter.SaveText(report, reportPath);
        Console.WriteLine($"报告已保存：{reportPath}");
        return report.WrittenCount > 0 ? 0 : 1;
    }

    private static MigrationPlan? BuildPlan(string rootArgument, string sourceId, string targetId, SimpleLoggerFactory factory, out GameVersion? source, out IReadOnlyList<LocalMod> mods)
    {
        source = null;
        mods = Array.Empty<LocalMod>();

        var root = ResolveRoot(rootArgument);
        if (root is null)
        {
            return null;
        }

        var scanner = new VersionScanner(factory.CreateLogger<VersionScanner>());
        var versions = scanner.Scan(root).Versions;

        source = FindVersionById(versions, sourceId);
        var target = FindVersionById(versions, targetId);
        if (source is null || target is null)
        {
            Console.Error.WriteLine(source is null ? $"找不到源版本：{sourceId}" : $"找不到目标版本：{targetId}");
            return null;
        }

        mods = InspectMods(source, factory);
        var targetMods = ModsPathResolver.ResolveForWrite(root, target.Id);

        using var modSource = new ModrinthSource(new SettingsStore().Load().BuildUserAgent());
        var planner = new MigrationPlanner(modSource, factory.CreateLogger<MigrationPlanner>());
        var progress = new Progress<string>(Console.WriteLine);
        return planner.CreatePlanAsync(source, mods, target, targetMods.Path!, progress).GetAwaiter().GetResult();
    }

    private static GameVersion? FindVersion(string root, string versionId, SimpleLoggerFactory factory)
    {
        var scanner = new VersionScanner(factory.CreateLogger<VersionScanner>());
        var versions = scanner.Scan(root).Versions;
        var version = FindVersionById(versions, versionId);
        if (version is null)
        {
            Console.Error.WriteLine($"找不到版本：{versionId}（可用：{string.Join(", ", versions.Select(static v => v.Id))}）");
        }

        return version;
    }

    private static GameVersion? FindVersionById(IReadOnlyList<GameVersion> versions, string versionId)
        => versions.FirstOrDefault(v => string.Equals(v.Id, versionId, StringComparison.OrdinalIgnoreCase))
           ?? versions.FirstOrDefault(v => v.Id.Contains(versionId, StringComparison.OrdinalIgnoreCase));

    private static IReadOnlyList<LocalMod> InspectMods(GameVersion version, SimpleLoggerFactory factory)
    {
        if (version.ModsPath.Path is null || !Directory.Exists(version.ModsPath.Path))
        {
            Console.Error.WriteLine($"该版本没有 mods 目录：{version.Id}");
            return Array.Empty<LocalMod>();
        }

        var inspector = new JarInspector(factory.CreateLogger<JarInspector>());
        var progress = new Progress<int>(count => Console.Write($"\r读取 jar：{count}"));
        var mods = inspector.InspectDirectory(version.ModsPath.Path, progress);
        Console.WriteLine();
        return mods;
    }

    private static void PrintMods(GameVersion version, IReadOnlyList<LocalMod> mods)
    {
        Console.WriteLine($"版本：{version.Summary}");
        Console.WriteLine($"mods 目录：{version.ModsPath.Path}（{version.ModsPath.Description}）");
        Console.WriteLine($"共 {mods.Count} 个 jar：");
        Console.WriteLine($"{"模组名",-32} {"版本",-22} {"加载器",-10} {"图标",-6} {"可解析",-6} 文件名");
        foreach (var mod in mods)
        {
            Console.WriteLine($"{Truncate(mod.NameForDisplay, 30),-32} {Truncate(mod.VersionDisplay, 20),-22} {mod.LoaderDisplay,-10} {(mod.IconBytes is not null ? "有" : "-"),-6} {(mod.IsParsed ? "是" : "否"),-6} {mod.FileName}");
        }

        var unparsed = mods.Count(static m => !m.IsParsed);
        var noIcon = mods.Count(static m => m.IconBytes is null);
        Console.WriteLine($"统计：解析失败 {unparsed}，无图标 {noIcon}");
    }

    private static string? ResolveRoot(string? argument)
    {
        if (!string.IsNullOrWhiteSpace(argument))
        {
            if (Directory.Exists(argument))
            {
                return Path.GetFullPath(argument);
            }

            Console.Error.WriteLine($"目录不存在：{argument}");
            return null;
        }

        var settings = new SettingsStore().Load();
        var found = MinecraftLocator.Find(settings.MinecraftRoot, AppPaths.BaseDirectory);
        if (found is null)
        {
            Console.Error.WriteLine("没找到 .minecraft 目录，请显式传入路径。");
        }

        return found;
    }

    private static string Sanitize(string value)
        => string.Join('_', value.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries));

    private static string Truncate(string value, int max)
        => value.Length <= max ? value : value[..(max - 1)] + "…";

    private static void PrintUsage()
    {
        Console.WriteLine("""
            MCModMigrator CLI —— 只读扫描 / 匹配 / 迁移（写入面积只有目标版本的 mods 目录）

              where  [minecraftRoot]                                定位 .minecraft
              scan   [minecraftRoot]                                列出所有版本 + 加载器判定
              list   <minecraftRoot> <versionId>                    列出某版本 mods 里的 jar
              export <minecraftRoot> <versionId> [输出目录]          导出 modlist.json + modlist.csv
              plan   <minecraftRoot> <源版本> <目标版本>              生成迁移计划（不写盘）
              migrate <minecraftRoot> <源版本> <目标版本> --yes      执行迁移（会写入目标 mods）

            日志：%LOCALAPPDATA%\MCModMigrator\logs\
            """);
    }
}

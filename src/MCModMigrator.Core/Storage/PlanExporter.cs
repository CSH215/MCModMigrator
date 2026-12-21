using System.Text;
using System.Text.Json;
using MCModMigrator.Core.Minecraft;
using MCModMigrator.Core.Migration;

namespace MCModMigrator.Core.Storage;

/// <summary>
/// 迁移计划的导出。计划文件就是「要写哪些文件」的清单，
/// 既是给人看的记录，也是下次重跑时 already-present 判定的依据。
/// </summary>
public static class PlanExporter
{
    public static void SaveJson(MigrationPlan plan, string path)
    {
        ArgumentNullException.ThrowIfNull(plan);
        EnsureDirectory(path);

        using var stream = File.Create(path);
        using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        writer.WriteStartObject();
        writer.WriteNumber("schemaVersion", 1);
        writer.WriteString("generatedAt", plan.CreatedAt);

        writer.WriteStartObject("source");
        WriteVersionInfo(writer, plan.Source.Id, plan.Source.MinecraftVersion, plan.Source.Loader.ToModrinthLoader(), plan.Source.LoaderVersion);
        writer.WriteEndObject();

        writer.WriteStartObject("target");
        WriteVersionInfo(writer, plan.Target.Id, plan.Target.MinecraftVersion, plan.Target.Loader.ToModrinthLoader(), plan.Target.LoaderVersion);
        writer.WriteString("modsPath", plan.TargetModsPath);
        writer.WriteEndObject();

        writer.WriteBoolean("canDownload", plan.CanDownload);
        writer.WriteString("blockingMessage", plan.BlockingMessage);
        writer.WriteString("summary", plan.Summary);

        writer.WriteStartArray("items");
        foreach (var item in plan.Items)
        {
            writer.WriteStartObject();
            writer.WriteString("fileName", item.SourceFileName);
            writer.WriteString("sha1", item.Sha1);
            writer.WriteString("modId", item.ModId);
            writer.WriteString("projectId", item.ProjectId);
            writer.WriteString("projectTitle", item.ProjectTitle);
            writer.WriteString("status", item.Status.ToString());
            writer.WriteString("statusDisplay", item.Status.ToDisplayName());
            writer.WriteString("reason", item.Reason);
            writer.WriteBoolean("isDependency", item.IsDependency);
            writer.WriteBoolean("selected", item.Selected);

            if (item.Resolved is { } resolved)
            {
                writer.WriteStartObject("resolved");
                writer.WriteString("versionId", resolved.VersionId);
                writer.WriteString("fileName", resolved.FileName);
                writer.WriteString("url", resolved.Url);
                writer.WriteString("sha1", resolved.Sha1);
                writer.WriteString("versionNumber", resolved.VersionNumber);
                writer.WriteNumber("size", resolved.Size);
                writer.WriteEndObject();
            }

            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    public static void SaveCsv(MigrationPlan plan, string path)
    {
        ArgumentNullException.ThrowIfNull(plan);
        EnsureDirectory(path);

        using var writer = new StreamWriter(path, false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        writer.WriteLine("状态,项目名,源文件名,目标文件名,是否依赖,说明");
        foreach (var item in plan.Items)
        {
            writer.WriteLine(string.Join(',',
                Escape(item.Status.ToDisplayName()),
                Escape(item.ProjectTitle ?? item.SourceDisplayName ?? string.Empty),
                Escape(item.SourceFileName),
                Escape(item.TargetFileName),
                item.IsDependency ? "是" : "否",
                Escape(item.Reason ?? item.Status.ToUserHint())));
        }
    }

    private static void WriteVersionInfo(Utf8JsonWriter writer, string versionId, string? minecraftVersion, string? loader, string? loaderVersion)
    {
        writer.WriteString("versionId", versionId);
        writer.WriteString("mcVersion", minecraftVersion);
        writer.WriteString("loader", loader);
        writer.WriteString("loaderVersion", loaderVersion);
    }

    private static string Escape(string value)
    {
        if (value.Contains('"') || value.Contains(',') || value.Contains('\n') || value.Contains('\r'))
        {
            return '"' + value.Replace("\"", "\"\"") + '"';
        }

        return value;
    }

    private static void EnsureDirectory(string path)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }
    }
}

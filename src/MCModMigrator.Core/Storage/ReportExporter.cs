using System.Text;
using System.Text.Json;
using MCModMigrator.Core.Migration;

namespace MCModMigrator.Core.Storage;

/// <summary>报告导出（txt / json / csv）。</summary>
public static class ReportExporter
{
    public static void SaveText(MigrationReport report, string path)
    {
        EnsureDirectory(path);
        File.WriteAllText(path, report.ToTextSummary(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    public static void SaveJson(MigrationReport report, string path)
    {
        EnsureDirectory(path);
        using var stream = File.Create(path);
        using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        writer.WriteStartObject();
        writer.WriteString("startedAt", report.StartedAt);
        writer.WriteString("finishedAt", report.FinishedAt);
        writer.WriteString("targetModsPath", report.TargetModsPath);
        writer.WriteString("planSummary", report.PlanSummary);
        writer.WriteBoolean("canceled", report.Canceled);
        writer.WriteString("fatalError", report.FatalError);
        writer.WriteNumber("writtenCount", report.WrittenCount);
        writer.WriteStartObject("counts");
        foreach (var pair in report.Counts)
        {
            writer.WriteNumber(pair.Key.ToString(), pair.Value);
        }

        writer.WriteEndObject();
        writer.WriteStartArray("entries");
        foreach (var entry in report.Entries)
        {
            writer.WriteStartObject();
            writer.WriteString("sourceFileName", entry.SourceFileName);
            writer.WriteString("targetFileName", entry.TargetFileName);
            writer.WriteString("projectTitle", entry.ProjectTitle);
            writer.WriteString("status", entry.Status.ToString());
            writer.WriteString("statusDisplay", entry.Status.ToDisplayName());
            writer.WriteString("message", entry.Message);
            writer.WriteString("targetPath", entry.TargetPath);
            writer.WriteBoolean("isDependency", entry.IsDependency);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    public static void SaveCsv(MigrationReport report, string path)
    {
        EnsureDirectory(path);
        using var writer = new StreamWriter(path, false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        writer.WriteLine("源文件名,目标文件名,项目名,状态,说明,目标路径,是否依赖");
        foreach (var entry in report.Entries)
        {
            writer.WriteLine(string.Join(',',
                Escape(entry.SourceFileName),
                Escape(entry.TargetFileName ?? string.Empty),
                Escape(entry.ProjectTitle ?? string.Empty),
                Escape(entry.Status.ToDisplayName()),
                Escape(entry.Message),
                Escape(entry.TargetPath ?? string.Empty),
                entry.IsDependency ? "是" : "否"));
        }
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

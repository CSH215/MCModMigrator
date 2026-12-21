using System.IO.Compression;
using System.Text;

namespace MCModMigrator.Core.Tests.TestSupport;

/// <summary>临时工作目录，测试结束自动删除。</summary>
internal sealed class TempWorkspace : IDisposable
{
    public TempWorkspace()
    {
        Root = Path.Combine(Path.GetTempPath(), "mcmodmigrator-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }

    public string Combine(params string[] parts)
    {
        var path = Root;
        foreach (var part in parts)
        {
            path = Path.Combine(path, part);
        }

        return path;
    }

    /// <summary>造一个 <c>.minecraft</c> 根目录。</summary>
    public string CreateMinecraftRoot() => Combine(".minecraft");

    /// <summary>
    /// 造一个版本目录。<paramref name="json"/> 为 null 表示不写 json（模拟残缺版本）。
    /// </summary>
    public string CreateVersion(string minecraftRoot, string versionId, string? json, params string[] modFileNames)
    {
        var versionDirectory = Path.Combine(minecraftRoot, "versions", versionId);
        Directory.CreateDirectory(versionDirectory);

        if (json is not null)
        {
            File.WriteAllText(Path.Combine(versionDirectory, versionId + ".json"), json, new UTF8Encoding(false));
        }

        if (modFileNames.Length > 0)
        {
            var modsDirectory = Path.Combine(versionDirectory, "mods");
            Directory.CreateDirectory(modsDirectory);
            foreach (var fileName in modFileNames)
            {
                File.WriteAllText(Path.Combine(modsDirectory, fileName), "placeholder");
            }
        }

        return versionDirectory;
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
        catch (Exception)
        {
            // 测试清理失败无所谓
        }
    }
}

/// <summary>造 jar 的小工具。</summary>
internal static class JarBuilder
{
    public static string Create(string jarPath, params (string EntryName, string Content)[] entries)
    {
        var directory = Path.GetDirectoryName(jarPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        if (File.Exists(jarPath))
        {
            File.Delete(jarPath);
        }

        using var archive = ZipFile.Open(jarPath, ZipArchiveMode.Create);
        foreach (var (entryName, content) in entries)
        {
            var entry = archive.CreateEntry(entryName);
            using var stream = entry.Open();
            using var writer = new StreamWriter(stream, new UTF8Encoding(false));
            writer.Write(content);
        }

        return jarPath;
    }

    public static string CreateWithBinary(string jarPath, (string EntryName, byte[] Content)[] binaryEntries, params (string EntryName, string Content)[] textEntries)
    {
        var directory = Path.GetDirectoryName(jarPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        if (File.Exists(jarPath))
        {
            File.Delete(jarPath);
        }

        using var archive = ZipFile.Open(jarPath, ZipArchiveMode.Create);
        foreach (var (entryName, content) in textEntries)
        {
            var entry = archive.CreateEntry(entryName);
            using var stream = entry.Open();
            using var writer = new StreamWriter(stream, new UTF8Encoding(false));
            writer.Write(content);
        }

        foreach (var (entryName, content) in binaryEntries)
        {
            var entry = archive.CreateEntry(entryName);
            using var stream = entry.Open();
            stream.Write(content, 0, content.Length);
        }

        return jarPath;
    }

    /// <summary>1x1 PNG，用来验证图标抽取。</summary>
    public static byte[] TinyPng() => Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8AAAwAB/wD/1Z7WAAAAAElFTkSuQmCC");
}

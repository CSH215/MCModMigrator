namespace MCModMigrator.Core.Storage;

/// <summary>
/// 程序自己的目录（默认都在 <c>%LOCALAPPDATA%\MCModMigrator</c> 下，绝不写进 .minecraft）。
/// 日志 / 暂存 / 导出这三个可以在设置里改成自定义目录。
/// ★ 注意：单文件发布时 <c>Assembly.Location</c> 返回空字符串、<c>CodeBase</c> 直接抛异常，
/// 要拿 exe 所在目录一律用 <see cref="BaseDirectory"/>（= <c>AppContext.BaseDirectory</c>）。
/// </summary>
public static class AppPaths
{
    public const string AppName = "MCModMigrator";

    private static string? _logsOverride;
    private static string? _stagingOverride;
    private static string? _exportOverride;

    /// <summary>用户自定义目录（null / 空字符串表示用默认值）。</summary>
    public static void Configure(string? logsDirectory, string? stagingDirectory, string? exportDirectory)
    {
        _logsOverride = Normalize(logsDirectory);
        _stagingOverride = Normalize(stagingDirectory);
        _exportOverride = Normalize(exportDirectory);
    }

    public static string LocalRoot
    {
        get
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(localAppData))
            {
                localAppData = Path.Combine(BaseDirectory, ".data");
            }

            return Path.Combine(localAppData, AppName);
        }
    }

    public static string DefaultLogsDirectory => Path.Combine(LocalRoot, "logs");

    public static string DefaultStagingDirectory => Path.Combine(LocalRoot, "staging");

    public static string DefaultExportDirectoryValue => Path.Combine(LocalRoot, "exports");

    public static string LogsDirectory => _logsOverride ?? DefaultLogsDirectory;

    /// <summary>下载暂存目录：全部下完并校验通过后才移入目标 mods，中途失败不留半成品。</summary>
    public static string StagingDirectory => _stagingOverride ?? DefaultStagingDirectory;

    public static string SettingsFile => Path.Combine(LocalRoot, "settings.json");

    public static string DefaultExportDirectory => _exportOverride ?? DefaultExportDirectoryValue;

    /// <summary>exe 所在目录。单文件下只能这样取。</summary>
    public static string BaseDirectory => AppContext.BaseDirectory;

    public static void EnsureDirectories()
    {
        Directory.CreateDirectory(LocalRoot);
        Directory.CreateDirectory(LogsDirectory);
        Directory.CreateDirectory(StagingDirectory);
    }

    /// <summary>清理上次异常退出留下的暂存目录（只清 staging，不碰别处）。</summary>
    public static void CleanStaging()
    {
        try
        {
            if (!Directory.Exists(StagingDirectory))
            {
                return;
            }

            foreach (var directory in Directory.EnumerateDirectories(StagingDirectory))
            {
                try
                {
                    Directory.Delete(directory, recursive: true);
                }
                catch (Exception)
                {
                    // 清不掉就算了，下次再说
                }
            }
        }
        catch (Exception)
        {
            // 同上
        }
    }

    /// <summary>把用户输入的路径规整成绝对路径；空字符串视为「用默认值」。</summary>
    public static string? Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            var expanded = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
            return Path.GetFullPath(expanded);
        }
        catch (Exception)
        {
            return null;
        }
    }
}

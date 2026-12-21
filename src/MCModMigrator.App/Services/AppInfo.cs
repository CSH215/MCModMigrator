using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace MCModMigrator.App.Services;

/// <summary>
/// 程序自身的版本与运行环境信息（设置页展示用）。
/// ★ 注意：单文件发布时 <c>Assembly.Location</c> 返回空字符串，
/// 所以「是不是单文件」直接用这个特性判断，进程路径用 <see cref="Environment.ProcessPath"/>。
/// </summary>
public static class AppInfo
{
    private static readonly Assembly Assembly = typeof(AppInfo).Assembly;

    public static Version? Version => Assembly.GetName().Version;

    /// <summary>AssemblyVersion，形如 1.0.0。</summary>
    public static string VersionText => Version is null ? "未知" : $"{Version.Major}.{Version.Minor}.{Version.Build}";

    public static string VersionDisplay => "v" + VersionText;

    /// <summary>带后缀的完整版本号（如有）。</summary>
    public static string InformationalVersion
    {
        get
        {
            var value = Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (string.IsNullOrWhiteSpace(value))
            {
                return VersionText;
            }

            var plusIndex = value.IndexOf('+');
            return plusIndex > 0 ? value[..plusIndex] : value;
        }
    }

    public static string RuntimeDisplay => RuntimeInformation.FrameworkDescription;

    public static string OsDisplay => RuntimeInformation.OSDescription;

    public static string ArchitectureDisplay => RuntimeInformation.ProcessArchitecture switch
    {
        Architecture.X64 => "x64",
        Architecture.X86 => "x86",
        Architecture.Arm64 => "ARM64",
        Architecture.Arm => "ARM",
        var other => other.ToString(),
    };

    public static bool IsSingleFile => string.IsNullOrEmpty(Assembly.Location);

    public static string DeploymentDisplay => IsSingleFile ? "单文件 exe（自包含运行时）" : "普通构建（需已安装 .NET 运行时）";

    public static string ProcessPath => Environment.ProcessPath ?? "(未知)";

    public static string ProcessPathDirectory
    {
        get
        {
            try
            {
                return Path.GetDirectoryName(Environment.ProcessPath ?? string.Empty) ?? AppContext.BaseDirectory;
            }
            catch (Exception)
            {
                return AppContext.BaseDirectory;
            }
        }
    }

    public static string ProcessArchitectureAndBits => $"{ArchitectureDisplay} / {(Environment.Is64BitProcess ? "64 位进程" : "32 位进程")}";

    public static string LogicalProcessors => $"{Environment.ProcessorCount} 个逻辑核心";
}

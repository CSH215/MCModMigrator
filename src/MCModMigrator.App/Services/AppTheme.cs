using System.Windows;

namespace MCModMigrator.App.Services;

/// <summary>
/// 主题切换（跟随系统 / 浅色 / 深色）。
/// ★ <c>Application.ThemeMode</c> 在 .NET 9 里被标记为实验性 API（WPF0001），
/// .NET 10 实测编译器已不报该诊断（清空 NoWarn 全量重建验证过），所以代码里切换是安全的。
/// </summary>
public static class AppTheme
{
    public const string System = "system";
    public const string Light = "light";
    public const string Dark = "dark";

    public static void Apply(string? mode)
    {
        if (Application.Current is not { } application)
        {
            return;
        }

        application.ThemeMode = mode?.Trim().ToLowerInvariant() switch
        {
            Light => ThemeMode.Light,
            Dark => ThemeMode.Dark,
            _ => ThemeMode.System,
        };
    }

    public static string Normalize(string? mode) => mode?.Trim().ToLowerInvariant() switch
    {
        Light => Light,
        Dark => Dark,
        _ => System,
    };
}

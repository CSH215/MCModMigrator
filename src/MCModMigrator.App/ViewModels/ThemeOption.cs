namespace MCModMigrator.App.ViewModels;

/// <summary>设置页的主题选项。</summary>
public sealed record ThemeOption(string Key, string Title, string Description)
{
    public static IReadOnlyList<ThemeOption> All { get; } = new[]
    {
        new ThemeOption("system", "跟随系统", "Windows 是深色就用深色"),
        new ThemeOption("light", "浅色", "始终浅色"),
        new ThemeOption("dark", "深色", "始终深色"),
    };

    public static ThemeOption FromKey(string? key)
        => All.FirstOrDefault(option => string.Equals(option.Key, key, StringComparison.OrdinalIgnoreCase)) ?? All[0];
}

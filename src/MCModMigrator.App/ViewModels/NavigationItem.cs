namespace MCModMigrator.App.ViewModels;

/// <summary>
/// 左侧导航的一项。以后加新页面只要在这里加一条 + 一个 UserControl。
/// </summary>
public sealed record NavigationItem(string Key, string Title, string Description, string Glyph)
{
    public const string HomeKey = "home";
    public const string MigrationKey = "migration";
    public const string SettingsKey = "settings";

    public static NavigationItem Home { get; } =
        new(HomeKey, "首页", "功能介绍与快速上手", "\uE80F");

    public static NavigationItem Migration { get; } =
        new(MigrationKey, "迁移", "选版本、看 MOD、一键迁移", "\uE8B7");

    public static NavigationItem Settings { get; } =
        new(SettingsKey, "设置", "版本信息、路径、下载参数", "\uE713");
}

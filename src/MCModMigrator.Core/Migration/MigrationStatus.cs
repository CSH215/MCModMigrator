namespace MCModMigrator.Core.Migration;

/// <summary>
/// 七态。分类必须清楚，绝不能都叫「失败」——它们的用户动作完全不同。
/// </summary>
public enum MigrationStatus
{
    /// <summary>已匹配到目标环境下可下载的版本。</summary>
    Ready = 0,

    /// <summary>项目在 Modrinth 上，但没有「目标 MC 版本 + 目标加载器」的版本 → 等作者适配。</summary>
    NoAdaptation = 1,

    /// <summary>本地构建 / 快照（名字带 -local / -snapshot / 没有版本号）→ 得去找整合包作者要。</summary>
    LocalBuild = 2,

    /// <summary>哈希在 Modrinth 查不到，不知道它是哪个项目 → 手动搜。</summary>
    UnknownSource = 3,

    /// <summary>能查到项目，但 jar 声明的加载器与目标加载器不符（多数是放错目录）。</summary>
    LoaderMismatch = 4,

    /// <summary>目标 mods 已有同一 project，跳过。</summary>
    AlreadyPresent = 5,

    /// <summary>网络 / 校验 / 写盘失败。</summary>
    Failed = 6,
}

public static class MigrationStatusExtensions
{
    public static string ToDisplayName(this MigrationStatus status) => status switch
    {
        MigrationStatus.Ready => "可迁移",
        MigrationStatus.NoAdaptation => "无适配",
        MigrationStatus.LocalBuild => "本地构建",
        MigrationStatus.UnknownSource => "未知来源",
        MigrationStatus.LoaderMismatch => "加载器不符",
        MigrationStatus.AlreadyPresent => "已存在",
        MigrationStatus.Failed => "失败",
        _ => status.ToString(),
    };

    /// <summary>给用户的一句话说明（报告里用）。</summary>
    public static string ToUserHint(this MigrationStatus status) => status switch
    {
        MigrationStatus.Ready => "会自动下载并写入目标 mods 目录",
        MigrationStatus.NoAdaptation => "该 MOD 尚未适配目标 MC 版本，等作者更新",
        MigrationStatus.LocalBuild => "疑似整合包作者本地编译/快照版本，Modrinth 上没有同哈希文件，需手动获取",
        MigrationStatus.UnknownSource => "Modrinth 上查不到这个文件，可能是 CurseForge 独占或私有修改版，需手动搜索",
        MigrationStatus.LoaderMismatch => "该 jar 的加载器与目标加载器不符，疑似放错目录",
        MigrationStatus.AlreadyPresent => "目标 mods 目录里已有同一项目，默认跳过（可勾选替换）",
        MigrationStatus.Failed => "处理失败，详见原因",
        _ => string.Empty,
    };
}

namespace MCModMigrator.Core.Minecraft;

/// <summary>
/// 定位 <c>.minecraft</c> 根目录。
/// 坑 12：这个工具要发给别人，别人可能不是 PCL、也可能装在 D 盘或 %APPDATA%，
/// 所以绝不写死作者自己的 <c>E:\MC\PCL2</c>。
/// </summary>
public static class MinecraftLocator
{
    /// <summary>
    /// 按优先级给出候选路径：
    /// ① 上次记住的路径 ② 程序同目录下的 .minecraft ③ 程序上一级目录下的 .minecraft
    /// ④ <c>%APPDATA%\.minecraft</c> ⑤ 当前用户的默认安装位置。
    /// </summary>
    public static IReadOnlyList<string> GetCandidates(string? rememberedRoot, string? appDirectory = null)
    {
        var candidates = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            string full;
            try
            {
                full = Path.GetFullPath(path.Trim().Trim('"'));
            }
            catch (Exception)
            {
                return;
            }

            if (seen.Add(full))
            {
                candidates.Add(full);
            }
        }

        Add(rememberedRoot);

        var appDir = string.IsNullOrWhiteSpace(appDirectory) ? AppContext.BaseDirectory : appDirectory!;
        Add(Path.Combine(appDir, ".minecraft"));
        Add(Path.Combine(appDir, "..", ".minecraft"));

        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        Add(Path.Combine(roaming, ".minecraft"));

        return candidates;
    }

    /// <summary>返回第一个看起来像 <c>.minecraft</c> 的候选路径，找不到返回 null。</summary>
    public static string? Find(string? rememberedRoot, string? appDirectory = null)
        => GetCandidates(rememberedRoot, appDirectory).FirstOrDefault(LooksLikeMinecraftRoot);

    /// <summary>含 <c>versions</c> 目录才认，避免把空目录当成游戏目录。</summary>
    public static bool LooksLikeMinecraftRoot(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            return Directory.Exists(Path.Combine(path, "versions"));
        }
        catch (Exception)
        {
            return false;
        }
    }
}

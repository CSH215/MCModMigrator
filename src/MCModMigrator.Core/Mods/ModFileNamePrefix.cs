using System.Text.RegularExpressions;

namespace MCModMigrator.Core.Mods;

/// <summary>
/// 文件名里的「中文名前缀」处理。
/// 国内整合包常把 MOD 改成 <c>[钠] sodium-fabric-26.2.jar</c>、<c>[玉 🔍] Jade-mc26.2.jar</c> 这种带方括号中文名的样子。
/// 迁移时用户希望这个中文名跟着走到新版本文件上，方便在 mods 目录里一眼认出来。
/// </summary>
public static class ModFileNamePrefix
{
    private static readonly Regex PrefixPattern = new(
        @"^(?:\s*\[[^\[\]]+\])+",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>取出开头的方括号前缀，多个连续前缀会拼在一起；没有则返回空字符串。形如 <c>[钠] </c>（带一个尾随空格）。</summary>
    public static string Extract(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return string.Empty;
        }

        var match = PrefixPattern.Match(fileName);
        if (!match.Success)
        {
            return string.Empty;
        }

        // 前缀后面可能还跟着空格，统一补一个，避免出现 "[钠]sodium.jar"
        return match.Value.Trim() + " ";
    }

    /// <summary>把源文件的中文名前缀加到目标文件名上；目标已有同样前缀则不重复添加。</summary>
    public static string Combine(string? sourceFileName, string? targetFileName)
    {
        if (string.IsNullOrWhiteSpace(targetFileName))
        {
            return string.Empty;
        }

        var prefix = Extract(sourceFileName);
        if (prefix.Length == 0)
        {
            return targetFileName;
        }

        return targetFileName.StartsWith(prefix.TrimStart(), StringComparison.Ordinal)
            ? targetFileName
            : prefix + targetFileName;
    }
}

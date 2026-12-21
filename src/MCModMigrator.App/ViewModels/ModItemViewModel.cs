using MCModMigrator.Core.Minecraft;
using MCModMigrator.Core.Mods;

namespace MCModMigrator.App.ViewModels;

/// <summary>MOD 列表里的一行。</summary>
public sealed class ModItemViewModel
{
    public ModItemViewModel(LocalMod mod, string? stateOverride = null)
    {
        Mod = mod;
        StateOverride = stateOverride;
    }

    public LocalMod Mod { get; }

    private string? StateOverride { get; }

    public byte[]? IconBytes => Mod.IconBytes;

    public string Name => Mod.NameForDisplay;

    public string Version => Mod.VersionDisplay;

    public string Loader => Mod.LoaderDisplay;

    public LoaderType LoaderType => Mod.DeclaredLoader ?? LoaderType.Vanilla;

    public string FileName => Mod.FileName;

    public string SizeText => FormatSize(Mod.FileSize);

    public string StateText
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(StateOverride))
            {
                return StateOverride!;
            }

            if (!Mod.IsParsed)
            {
                return "无法解析";
            }

            if (Mod.LooksLikeLocalBuild)
            {
                return "本地构建";
            }

            return Mod.DeclaredLoader is null ? string.Empty : string.Empty;
        }
    }

    public bool HasState => !string.IsNullOrWhiteSpace(StateText);

    public string ToolTipText =>
        $"{FileName}{Environment.NewLine}" +
        $"模组名：{Name}{Environment.NewLine}" +
        $"版本：{Version}　加载器：{Loader}　大小：{SizeText}{Environment.NewLine}" +
        $"模组 id：{Mod.ModId ?? "未知"}{Environment.NewLine}" +
        $"元数据：{Mod.MetadataFile ?? "无"}{Environment.NewLine}" +
        $"sha1：{Mod.Sha1}{Environment.NewLine}" +
        $"路径：{Mod.FilePath}";

    private static string FormatSize(long bytes)
    {
        if (bytes <= 0)
        {
            return "-";
        }

        if (bytes < 1024)
        {
            return $"{bytes} B";
        }

        if (bytes < 1024 * 1024)
        {
            return $"{bytes / 1024.0:0.0} KB";
        }

        return $"{bytes / (1024.0 * 1024.0):0.0} MB";
    }
}

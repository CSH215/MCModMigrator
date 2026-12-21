using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MCModMigrator.Core.Migration;
using MCModMigrator.Core.Storage;
using Microsoft.Win32;

namespace MCModMigrator.App.ViewModels;

/// <summary>计划里的一行（可勾选）。</summary>
public sealed class PlanItemViewModel : ObservableObject
{
    private readonly MigrationPlanItem _item;
    private bool _selected;

    public PlanItemViewModel(MigrationPlanItem item)
    {
        _item = item;
        _selected = item.Selected;
    }

    public MigrationPlanItem Item => _item;

    public bool Selected
    {
        get => _selected;
        set
        {
            if (SetProperty(ref _selected, value))
            {
                // 同步回模型，执行器只认模型上的 Selected
                _item.Selected = value;
            }
        }
    }

    public bool CanSelect => _item.Status is MigrationStatus.Ready or MigrationStatus.AlreadyPresent;

    public string DisplayName => _item.DisplayName;

    public string SourceFileName => _item.SourceFileName;

    public string TargetFileName => _item.TargetFileName;

    public string StatusDisplay => _item.StatusDisplay;

    public MigrationStatus Status => _item.Status;

    public string Reason => _item.Reason ?? _item.Status.ToUserHint();

    public bool IsDependency => _item.IsDependency;

    public string SizeText => _item.Resolved is { Size: > 0 } resolved
        ? $"{resolved.Size / 1024.0:0.0} KB"
        : "-";
}

/// <summary>
/// 写盘前的计划确认页。列出「要写哪些文件」，可逐项勾选/取消。
/// </summary>
public partial class PlanViewModel : ObservableObject
{
    public PlanViewModel(MigrationPlan plan)
    {
        Plan = plan;
        Items = new ObservableCollection<PlanItemViewModel>(plan.Items.Select(static item => new PlanItemViewModel(item)));
        foreach (var item in Items)
        {
            item.PropertyChanged += OnItemPropertyChanged;
        }
    }

    public MigrationPlan Plan { get; }

    public ObservableCollection<PlanItemViewModel> Items { get; }

    public string SourceSummary => Plan.Source.Summary;

    public string TargetSummary => Plan.Target.Summary;

    public string TargetModsPath => Plan.TargetModsPath;

    public string Summary => Plan.Summary;

    public bool CanDownload => Plan.CanDownload;

    public string? BlockingMessage => Plan.BlockingMessage;

    public string RedLineText =>
        "红线：只往上面这个 mods 目录里【新增】文件。同名或同项目的旧文件会被改名为 .bak 备份，绝不删除；" +
        "不碰 PCL 配置、versions 里的 json、存档和 config。";

    public int SelectedCount => Items.Count(static i => i.Selected);

    public string SelectedSummary => CanDownload
        ? $"已勾选 {SelectedCount} 项将被写入（共 {Items.Count} 项）"
        : "当前计划只能导出名单，不能下载";

    [RelayCommand]
    private void SelectAll()
    {
        foreach (var item in Items)
        {
            if (item.CanSelect)
            {
                item.Selected = true;
            }
        }
    }

    [RelayCommand]
    private void SelectNone()
    {
        foreach (var item in Items)
        {
            item.Selected = false;
        }
    }

    [RelayCommand]
    private void SelectReadyOnly()
    {
        foreach (var item in Items)
        {
            item.Selected = item.Status == MigrationStatus.Ready;
        }
    }

    [RelayCommand]
    private void ExportPlan()
    {
        var dialog = new SaveFileDialog
        {
            Title = "导出迁移计划",
            Filter = "JSON 计划 (*.json)|*.json",
            FileName = $"plan-{Sanitize(Plan.Source.Id)}-to-{Sanitize(Plan.Target.Id)}.json",
            InitialDirectory = Directory.Exists(AppPaths.DefaultExportDirectory) ? AppPaths.DefaultExportDirectory : AppPaths.LocalRoot,
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        PlanExporter.SaveJson(Plan, dialog.FileName);
        PlanExporter.SaveCsv(Plan, Path.ChangeExtension(dialog.FileName, ".csv"));
    }

    private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlanItemViewModel.Selected))
        {
            OnPropertyChanged(nameof(SelectedCount));
            OnPropertyChanged(nameof(SelectedSummary));
        }
    }

    private static string Sanitize(string value)
        => string.Join('_', value.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries));
}

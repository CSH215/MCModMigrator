using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MCModMigrator.Core.Migration;
using MCModMigrator.Core.Storage;
using Microsoft.Win32;

namespace MCModMigrator.App.ViewModels;

/// <summary>迁移完成后的报告窗口。</summary>
public partial class ReportViewModel : ObservableObject
{
    public ReportViewModel(MigrationReport report)
    {
        Report = report;
        Entries = new ObservableCollection<ReportEntry>(report.Entries);
        CountsDisplay = string.Join("　", report.Entries
            .GroupBy(static e => e.Status)
            .OrderBy(static g => g.Key)
            .Select(static g => $"{g.Key.ToDisplayName()} {g.Count()}"));
    }

    public MigrationReport Report { get; }

    public ObservableCollection<ReportEntry> Entries { get; }

    public string Title => Report.Canceled ? "迁移已取消" : "迁移报告";

    public string Headline => Report.Canceled
        ? "已取消，暂存目录已清理，目标 mods 目录没有留下半成品"
        : $"成功写入 {Report.WrittenCount} 个文件，耗时 {Report.Duration.TotalSeconds:0.0} 秒";

    public string CountsDisplay { get; }

    public string TargetModsPath => Report.TargetModsPath;

    public string PlanSummary => Report.PlanSummary;

    public string? FatalError => Report.FatalError;

    [RelayCommand]
    private void ExportText()
    {
        var path = AskSavePath("文本报告 (*.txt)|*.txt", $"report-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
        if (path is null)
        {
            return;
        }

        ReportExporter.SaveText(Report, path);
        MessageBox.Show($"报告已保存：\n{path}", "导出完成", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    [RelayCommand]
    private void ExportCsv()
    {
        var path = AskSavePath("CSV 表格 (*.csv)|*.csv", $"report-{DateTime.Now:yyyyMMdd-HHmmss}.csv");
        if (path is null)
        {
            return;
        }

        ReportExporter.SaveCsv(Report, path);
        MessageBox.Show($"报告已保存：\n{path}", "导出完成", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    [RelayCommand]
    private void ExportJson()
    {
        var path = AskSavePath("JSON (*.json)|*.json", $"report-{DateTime.Now:yyyyMMdd-HHmmss}.json");
        if (path is null)
        {
            return;
        }

        ReportExporter.SaveJson(Report, path);
        MessageBox.Show($"报告已保存：\n{path}", "导出完成", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    [RelayCommand]
    private void OpenTargetFolder()
    {
        try
        {
            if (!Directory.Exists(TargetModsPath))
            {
                MessageBox.Show($"目录不存在：\n{TargetModsPath}", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{TargetModsPath}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show($"打不开目录：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    [RelayCommand]
    private void OpenLogsFolder()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.LogsDirectory);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppPaths.LogsDirectory}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show($"打不开日志目录：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static string? AskSavePath(string filter, string defaultFileName)
    {
        var dialog = new SaveFileDialog
        {
            Title = "导出报告",
            Filter = filter,
            FileName = defaultFileName,
            InitialDirectory = Directory.Exists(AppPaths.DefaultExportDirectory) ? AppPaths.DefaultExportDirectory : AppPaths.LocalRoot,
        };

        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MCModMigrator.App.Services;
using MCModMigrator.App.Views;
using MCModMigrator.Core.Logging;
using MCModMigrator.Core.Minecraft;
using MCModMigrator.Core.Migration;
using MCModMigrator.Core.Mods;
using MCModMigrator.Core.Sources;
using MCModMigrator.Core.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace MCModMigrator.App.ViewModels;

/// <summary>
/// 主窗口逻辑。界面层只做绑定，真正的扫描/匹配/下载全在 Core 里。
/// </summary>
public partial class MainViewModel : ObservableObject
{
    private readonly SettingsStore _settingsStore;
    private readonly SimpleLoggerFactory _loggerFactory;
    private readonly ILogger<MainViewModel> _logger;
    private readonly VersionScanner _scanner;
    private readonly JarInspector _inspector;
    private readonly AppSettings _settings;

    private CancellationTokenSource? _cts;

    public MainViewModel(AppSettings settings, SettingsStore settingsStore, SimpleLoggerFactory loggerFactory)
    {
        _settings = settings;
        _settingsStore = settingsStore;
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<MainViewModel>();
        _scanner = new VersionScanner(loggerFactory.CreateLogger<VersionScanner>());
        _inspector = new JarInspector(loggerFactory.CreateLogger<JarInspector>());

        ModsView = CollectionViewSource.GetDefaultView(Mods);
        ModsView.Filter = FilterMod;

        _minecraftRoot = settings.MinecraftRoot ?? string.Empty;
        _releaseOnly = settings.ReleaseOnly;

        NavigationItems = new ObservableCollection<NavigationItem>
        {
            NavigationItem.Home,
            NavigationItem.Migration,
            NavigationItem.Settings,
        };
        PrimaryNavigationItems = new ObservableCollection<NavigationItem>
        {
            NavigationItem.Home,
            NavigationItem.Migration,
        };
        _selectedNavigation = NavigationItems[0];
        _selectedPrimaryNavigation = PrimaryNavigationItems[0];
        _isNavExpanded = !settings.NavCollapsed;
        _themeOption = ThemeOption.FromKey(settings.ThemeMode);
        _logsDirectoryInput = settings.LogsDirectory ?? AppPaths.DefaultLogsDirectory;
        _stagingDirectoryInput = settings.StagingDirectory ?? AppPaths.DefaultStagingDirectory;
        _exportDirectoryInput = settings.ExportDirectory ?? AppPaths.DefaultExportDirectoryValue;

        var concurrency = Math.Clamp(settings.MaxConcurrency, 1, 16);
        _maxConcurrency = ConcurrencyOptions.Contains(concurrency) ? concurrency : 8;
        _userAgentContact = settings.UserAgentContact;
    }

    public ObservableCollection<GameVersion> Versions { get; } = new();

    public ObservableCollection<ModItemViewModel> Mods { get; } = new();

    public ICollectionView ModsView { get; }

    [ObservableProperty]
    private string _minecraftRoot;

    [ObservableProperty]
    private GameVersion? _selectedSourceVersion;

    [ObservableProperty]
    private GameVersion? _selectedTargetVersion;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private string _statusText = "就绪";

    [ObservableProperty]
    private string? _loaderWarning;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private double _progressValue;

    [ObservableProperty]
    private bool _isProgressIndeterminate;

    [ObservableProperty]
    private string _modsPathText = "未选择源版本";

    [ObservableProperty]
    private string _sourceSummary = "未选择源版本";

    [ObservableProperty]
    private string _targetSummary = "未选择目标版本";

    [ObservableProperty]
    private string _modCountText = "0 个 MOD";

    [ObservableProperty]
    private bool _releaseOnly;

    [ObservableProperty]
    private string _targetModsPathText = "未选择目标版本";

    [ObservableProperty]
    private bool _hasSourceSelection;

    /// <summary>手动指定的目标 mods 目录（坑 4/13：永远保留这个入口）。</summary>
    [ObservableProperty]
    private string? _manualTargetModsPath;

    // ── 左侧导航 ────────────────────────────────────────────────
    public ObservableCollection<NavigationItem> NavigationItems { get; }

    /// <summary>侧边栏主区域的两项（首页 / 迁移）；「设置」固定在底部单独一个按钮。</summary>
    public ObservableCollection<NavigationItem> PrimaryNavigationItems { get; }

    [ObservableProperty]
    private NavigationItem _selectedNavigation;

    [ObservableProperty]
    private NavigationItem? _selectedPrimaryNavigation;

    [ObservableProperty]
    private bool _isNavExpanded = true;

    public bool IsHomePage => SelectedNavigation?.Key == NavigationItem.HomeKey;

    public bool IsMigrationPage => SelectedNavigation?.Key == NavigationItem.MigrationKey;

    public bool IsSettingsPage => SelectedNavigation?.Key == NavigationItem.SettingsKey;

    public GridLength NavColumnWidth => IsNavExpanded ? new GridLength(232) : new GridLength(64);

    public string NavToggleToolTip => IsNavExpanded ? "折叠菜单" : "展开菜单";

    /// <summary>首页的一句状态摘要。</summary>
    public string HomeSummary
    {
        get
        {
            if (Versions.Count == 0)
            {
                return string.IsNullOrWhiteSpace(MinecraftRoot)
                    ? "还没有定位 .minecraft 目录，去「迁移」页点「浏览…」选一下。"
                    : $"已指向 {MinecraftRoot}，去「迁移」页点「重新扫描」。";
            }

            var source = SelectedSourceVersion is null
                ? "还没选源版本"
                : $"当前源版本：{SelectedSourceVersion.Id}（{SelectedSourceVersion.MinecraftVersionDisplay} / {SelectedSourceVersion.LoaderDisplay}）";

            return $"已识别 {Versions.Count} 个版本，{source}";
        }
    }

    /// <summary>页面跳转（首页上的按钮用）。</summary>
    [RelayCommand]
    private void Navigate(string? key)
    {
        var target = NavigationItems.FirstOrDefault(item => item.Key == key);
        if (target is not null)
        {
            SelectedNavigation = target;
        }
    }

    // ── 设置页：软件信息 ────────────────────────────────────────
    public string VersionDisplay => AppInfo.VersionDisplay;

    public string InformationalVersionDisplay => AppInfo.InformationalVersion;

    public string RuntimeDisplay => $"{AppInfo.RuntimeDisplay}（{AppInfo.ProcessArchitectureAndBits}）";

    public string OsDisplay => AppInfo.OsDisplay;

    public string DeploymentDisplay => $"{AppInfo.DeploymentDisplay}｜{AppInfo.LogicalProcessors}";

    public string ProcessPathDisplay => AppInfo.ProcessPath;

    public string AppDirectory => AppPaths.BaseDirectory;

    public string SettingsFilePath => _settingsStore.FilePath;

    public string StagingDirectory => AppPaths.StagingDirectory;

    public string ExportDirectory => AppPaths.DefaultExportDirectory;

    // ── 设置页：可调参数 ────────────────────────────────────────
    /// <summary>并发数候选值（用下拉框而不是滑块：Fluent 滑块模板里写死了强调色，改不动）。</summary>
    public IReadOnlyList<int> ConcurrencyOptions { get; } = new[] { 1, 2, 3, 4, 6, 8, 12, 16 };

    [ObservableProperty]
    private int _maxConcurrency = 8;

    [ObservableProperty]
    private string? _userAgentContact;

    public string UserAgentPreview => $"实际发送：{_settings.BuildUserAgent(AppInfo.VersionText)}";

    // ── 设置页：主题 ────────────────────────────────────────────
    public IReadOnlyList<ThemeOption> ThemeOptions => ThemeOption.All;

    [ObservableProperty]
    private ThemeOption _themeOption;

    // ── 设置页：可自定义目录 ────────────────────────────────────
    [ObservableProperty]
    private string? _logsDirectoryInput;

    [ObservableProperty]
    private string? _stagingDirectoryInput;

    [ObservableProperty]
    private string? _exportDirectoryInput;

    public string LogDirectory => AppPaths.LogsDirectory;

    /// <summary>启动时：自动定位 .minecraft 并扫描。</summary>
    public async Task InitializeAsync()
    {
        if (!string.IsNullOrWhiteSpace(MinecraftRoot) && MinecraftLocator.LooksLikeMinecraftRoot(MinecraftRoot))
        {
            await RescanAsync();
            return;
        }

        var found = MinecraftLocator.Find(_settings.MinecraftRoot, AppPaths.BaseDirectory);
        if (found is not null)
        {
            MinecraftRoot = found;
            await RescanAsync();
        }
        else
        {
            StatusText = "没找到 .minecraft，请点「浏览」手动指定";
        }
    }

    /// <summary>首次运行的红线确认（只弹一次）。</summary>
    public void ShowRedLineNoticeIfNeeded()
    {
        if (_settings.RedLineNoticeAccepted)
        {
            return;
        }

        MessageBox.Show(
            "这个工具只做一件事：把你选的目标版本的 mods 目录里【新增】MOD 文件。\n\n" +
            "· 不删任何文件，遇到冲突只把旧文件改名为 .bak 备份\n" +
            "· 不修改 PCL 的任何配置，不改 versions 里的 json，不动存档和 config\n" +
            "· 下载全部先落到临时目录，校验通过后才移进 mods\n\n" +
            "每次真正写盘之前，都会先给你看一份「要写哪些文件」的清单。",
            "先说清楚：我不会动你的游戏文件",
            MessageBoxButton.OK,
            MessageBoxImage.Information);

        _settings.RedLineNoticeAccepted = true;
        _settingsStore.Save(_settings);
    }

    [RelayCommand]
    private async Task BrowseRootAsync()
    {
        var dialog = new OpenFolderDialog
        {
            Title = "选择 .minecraft 目录（里面应该有 versions 文件夹）",
            Multiselect = false,
        };

        if (Directory.Exists(MinecraftRoot))
        {
            dialog.InitialDirectory = MinecraftRoot;
        }

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        MinecraftRoot = dialog.FolderName;
        await RescanAsync();
    }

    [RelayCommand]
    private async Task RescanAsync()
    {
        if (IsBusy)
        {
            return;
        }

        var root = MinecraftRoot?.Trim();
        if (string.IsNullOrWhiteSpace(root) || !MinecraftLocator.LooksLikeMinecraftRoot(root))
        {
            MessageBox.Show(
                "这个目录下没有 versions 文件夹，看起来不是 .minecraft 目录。\n\n请选择包含 versions 的那一层。",
                "目录无效",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        IsBusy = true;
        IsProgressIndeterminate = true;
        StatusText = "正在扫描版本…";
        try
        {
            var result = await Task.Run(() => _scanner.Scan(root));

            Versions.Clear();
            foreach (var version in result.Versions)
            {
                Versions.Add(ApplyManualMinecraftVersion(version));
            }

            _settings.MinecraftRoot = root;
            _settingsStore.Save(_settings);

            RestoreSelection();
            OnPropertyChanged(nameof(HomeSummary));

            var warningText = result.Warnings.Count > 0 ? $"，{result.Warnings.Count} 条告警（详见日志）" : string.Empty;
            StatusText = $"扫描完成：{Versions.Count} 个版本{warningText}";
            foreach (var warning in result.Warnings)
            {
                _logger.LogWarning("{Warning}", warning);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "扫描版本失败");
            MessageBox.Show($"扫描失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            IsBusy = false;
            IsProgressIndeterminate = false;
        }
    }

    [RelayCommand]
    private async Task ExportModListAsync()
    {
        if (SelectedSourceVersion is null)
        {
            MessageBox.Show("请先选择一个源版本。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "导出 MOD 名单",
            Filter = "JSON 名单 (*.json)|*.json",
            FileName = $"modlist-{Sanitize(SelectedSourceVersion.Id)}.json",
            InitialDirectory = Directory.Exists(AppPaths.DefaultExportDirectory) ? AppPaths.DefaultExportDirectory : AppPaths.LocalRoot,
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            var document = ModListDocument.FromLocalMods(MinecraftRoot, SelectedSourceVersion, Mods.Select(static m => m.Mod).ToList());
            document.SaveJson(dialog.FileName);

            var csvPath = Path.ChangeExtension(dialog.FileName, ".csv");
            document.SaveCsv(csvPath);

            StatusText = $"已导出 {document.Mods.Count} 个 MOD";
            MessageBox.Show($"已导出 {document.Mods.Count} 个 MOD：\n{dialog.FileName}\n{csvPath}", "导出完成", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "导出名单失败");
            MessageBox.Show($"导出失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    [RelayCommand]
    private void ImportModList()
    {
        var dialog = new OpenFileDialog
        {
            Title = "导入 MOD 名单",
            Filter = "JSON 名单 (*.json)|*.json",
            InitialDirectory = Directory.Exists(AppPaths.DefaultExportDirectory) ? AppPaths.DefaultExportDirectory : AppPaths.LocalRoot,
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            var document = ModListDocument.Load(dialog.FileName);

            Mods.Clear();
            foreach (var entry in document.Mods)
            {
                var mod = new LocalMod
                {
                    FilePath = entry.FileName,
                    Sha1 = entry.Sha1,
                    ModId = entry.ModId,
                    DisplayName = entry.Name,
                    Version = entry.Version,
                    DeclaredLoader = ParseLoader(entry.Loader),
                    FileSize = entry.Size,
                    IsParsed = true,
                };

                Mods.Add(new ModItemViewModel(mod, "名单"));
            }

            ModCountText = $"{Mods.Count} 个 MOD（来自名单）";
            ModsPathText = $"导入的名单：{dialog.FileName}";
            SourceSummary = $"{document.VersionId ?? "未知版本"}（MC {document.MinecraftVersion ?? "?"} / {document.Loader ?? "?"}）";
            StatusText = $"已导入名单：{Mods.Count} 条";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "导入名单失败");
            MessageBox.Show($"导入失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    [RelayCommand]
    private void OpenLogsFolder() => OpenInExplorer(AppPaths.LogsDirectory);

    [RelayCommand]
    private void OpenModsFolder()
    {
        var path = SelectedTargetVersion?.ModsPath.Path ?? SelectedSourceVersion?.ModsPath.Path;
        if (string.IsNullOrWhiteSpace(path))
        {
            MessageBox.Show("还没有可打开的 mods 目录。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        OpenInExplorer(path!);
    }

    [RelayCommand]
    private void Cancel()
    {
        if (_cts is { IsCancellationRequested: false })
        {
            _cts.Cancel();
            StatusText = "正在取消…";
        }
    }

    [RelayCommand]
    private void SetSourceMinecraftVersion() => SetManualMinecraftVersion(isSource: true);

    [RelayCommand]
    private void SetTargetMinecraftVersion() => SetManualMinecraftVersion(isSource: false);

    /// <summary>手动指定目标 mods 目录（别人机器上目录布局千奇百怪，永远留这个出口）。</summary>
    [RelayCommand]
    private void SetManualTargetModsPath()
    {
        var dialog = new OpenFolderDialog
        {
            Title = "手动指定目标 mods 目录",
            Multiselect = false,
        };

        var current = SelectedTargetVersion?.ModsPath.Path;
        if (!string.IsNullOrWhiteSpace(current) && Directory.Exists(current))
        {
            dialog.InitialDirectory = current;
        }
        else if (Directory.Exists(MinecraftRoot))
        {
            dialog.InitialDirectory = MinecraftRoot;
        }

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        ManualTargetModsPath = dialog.FolderName;
        TargetModsPathText = $"{ManualTargetModsPath}（手动指定）";
        StatusText = "已手动指定目标 mods 目录";
    }

    /// <summary>生成计划 → 计划确认页 → 下载 → 报告。</summary>
    [RelayCommand]
    private async Task StartMigrationAsync()
    {
        if (IsBusy)
        {
            return;
        }

        if (SelectedSourceVersion is null || SelectedTargetVersion is null)
        {
            MessageBox.Show("请先选择源版本和目标版本。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (Mods.Count == 0)
        {
            MessageBox.Show("源版本里没有可迁移的 MOD。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (!MinecraftLocator.LooksLikeMinecraftRoot(MinecraftRoot))
        {
            MessageBox.Show("当前 .minecraft 目录无效，请重新选择。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // 目标 mods 目录判定（坑 4 / 13）：命中共享目录必须让用户确认；手动指定的优先
        ModsPathResolution targetMods;
        if (!string.IsNullOrWhiteSpace(ManualTargetModsPath))
        {
            if (!Directory.Exists(ManualTargetModsPath))
            {
                MessageBox.Show($"手动指定的 mods 目录不存在：\n{ManualTargetModsPath}", "目录无效", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            targetMods = new ModsPathResolution(ManualTargetModsPath, ModsPathKind.Isolated, "手动指定");
        }
        else
        {
            targetMods = ModsPathResolver.ResolveForWrite(MinecraftRoot, SelectedTargetVersion.Id);
        }

        if (targetMods.Path is null)
        {
            MessageBox.Show("无法确定目标版本的 mods 目录。", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        if (targetMods.Kind == ModsPathKind.Shared)
        {
            var answer = MessageBox.Show(
                $"版本「{SelectedTargetVersion.Id}」没有独立的 mods 目录。\n\n" +
                $"将写入共享目录：\n{targetMods.Path}\n\n" +
                "共享目录会被多个版本共用，MOD 装错版本可能让别的版本起不来。确定继续吗？",
                "确认写入位置",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (answer != MessageBoxResult.Yes)
            {
                StatusText = "已取消";
                return;
            }
        }

        if (IsGameRunning())
        {
            MessageBox.Show(
                "检测到 PCL 或游戏进程正在运行。\n\n建议先关闭游戏再迁移，否则 mods 里的 jar 可能被占用导致写入失败。",
                "提示",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }

        _cts = new CancellationTokenSource();
        IsBusy = true;
        ProgressValue = 0;
        IsProgressIndeterminate = true;
        ModrinthSource? source = null;

        try
        {
            source = new ModrinthSource(_settings.BuildUserAgent(AppInfo.VersionText), logger: _loggerFactory.CreateLogger<ModrinthSource>());
            var planner = new MigrationPlanner(source, _loggerFactory.CreateLogger<MigrationPlanner>())
            {
                ReleaseOnly = ReleaseOnly,
            };

            var planningProgress = new Progress<string>(message => StatusText = message);
            var plan = await planner.CreatePlanAsync(
                SelectedSourceVersion,
                Mods.Select(static m => m.Mod).ToList(),
                SelectedTargetVersion,
                targetMods.Path!,
                planningProgress,
                _cts.Token);

            IsProgressIndeterminate = false;

            // 写盘前必须让用户看到「要写这些文件」的清单
            var planWindow = new PlanWindow
            {
                Owner = Application.Current.MainWindow,
                DataContext = new PlanViewModel(plan),
            };

            if (planWindow.ShowDialog() != true)
            {
                StatusText = "已取消，未写入任何文件";
                return;
            }

            if (!plan.CanDownload)
            {
                MessageBox.Show(
                    plan.BlockingMessage ?? "当前计划不可下载。",
                    "只能导出名单",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            var executor = new MigrationExecutor(
                source,
                maxConcurrency: Math.Clamp(_settings.MaxConcurrency, 1, 16),
                logger: _loggerFactory.CreateLogger<MigrationExecutor>());

            var downloadProgress = new Progress<MigrationProgress>(p =>
            {
                ProgressValue = p.Total == 0 ? 0 : p.Completed * 100.0 / p.Total;
                StatusText = $"正在写入 {p.Completed}/{p.Total}：{p.CurrentFile}";
            });

            var report = await executor.ExecuteAsync(plan, downloadProgress, _cts.Token);

            ProgressValue = 100;
            StatusText = report.Canceled
                ? "已取消（暂存目录已清理）"
                : $"迁移完成：成功写入 {report.WrittenCount} 个文件";

            var reportWindow = new ReportWindow
            {
                Owner = Application.Current.MainWindow,
                DataContext = new ReportViewModel(report),
            };

            reportWindow.ShowDialog();
        }
        catch (OperationCanceledException)
        {
            StatusText = "已取消";
        }
        catch (ModSourceException ex)
        {
            _logger.LogError(ex, "Modrinth 请求失败");
            MessageBox.Show(ex.Message, "网络请求失败", MessageBoxButton.OK, MessageBoxImage.Error);
            StatusText = "网络请求失败";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "迁移失败");
            MessageBox.Show($"迁移失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            StatusText = "迁移失败";
        }
        finally
        {
            source?.Dispose();
            _cts?.Dispose();
            _cts = null;
            IsBusy = false;
            IsProgressIndeterminate = false;
        }
    }

    partial void OnSearchTextChanged(string value) => ModsView.Refresh();

    partial void OnSelectedSourceVersionChanged(GameVersion? value)
    {
        HasSourceSelection = value is not null;
        if (value is null)
        {
            return;
        }

        _settings.LastSourceVersionId = value.Id;
        _settingsStore.Save(_settings);
        UpdateLoaderWarning();
        OnPropertyChanged(nameof(HomeSummary));
        _ = LoadModsAsync(value);
    }

    partial void OnSelectedTargetVersionChanged(GameVersion? value)
    {
        if (value is not null)
        {
            _settings.LastTargetVersionId = value.Id;
            _settingsStore.Save(_settings);
            TargetSummary = value.Summary;

            // 换目标版本后，之前手动指定的 mods 路径就失效了，重置
            ManualTargetModsPath = null;

            var mods = ModsPathResolver.ResolveForWrite(MinecraftRoot, value.Id);
            TargetModsPathText = mods.Path is null ? "无法确定 mods 目录" : $"{mods.Path}（{mods.Description}）";
        }
        else
        {
            TargetSummary = "未选择目标版本";
            TargetModsPathText = "未选择目标版本";
        }

        UpdateLoaderWarning();
    }

    partial void OnReleaseOnlyChanged(bool value)
    {
        _settings.ReleaseOnly = value;
        _settingsStore.Save(_settings);
    }

    partial void OnSelectedNavigationChanged(NavigationItem value)
    {
        OnPropertyChanged(nameof(IsHomePage));
        OnPropertyChanged(nameof(IsMigrationPage));
        OnPropertyChanged(nameof(IsSettingsPage));

        // 设置页固定在侧边栏底部，不属于主列表，切过去时主列表不高亮
        if (value.Key != NavigationItem.SettingsKey && !ReferenceEquals(SelectedPrimaryNavigation, value))
        {
            SelectedPrimaryNavigation = value;
        }
    }

    partial void OnSelectedPrimaryNavigationChanged(NavigationItem? value)
    {
        if (value is not null && !ReferenceEquals(SelectedNavigation, value))
        {
            SelectedNavigation = value;
        }
    }

    partial void OnIsNavExpandedChanged(bool value)
    {
        OnPropertyChanged(nameof(NavColumnWidth));
        OnPropertyChanged(nameof(NavToggleToolTip));

        _settings.NavCollapsed = !value;
        _settingsStore.Save(_settings);
    }

    partial void OnThemeOptionChanged(ThemeOption value)
    {
        if (value is null)
        {
            return;
        }

        _settings.ThemeMode = value.Key;
        _settingsStore.Save(_settings);
        AppTheme.Apply(value.Key);
    }

    partial void OnLogsDirectoryInputChanged(string? value) => ApplyDirectorySettings();

    partial void OnStagingDirectoryInputChanged(string? value) => ApplyDirectorySettings();

    partial void OnExportDirectoryInputChanged(string? value) => ApplyDirectorySettings();

    /// <summary>折叠 / 展开左侧菜单。</summary>
    [RelayCommand]
    private void ToggleNav() => IsNavExpanded = !IsNavExpanded;

    /// <summary>为某个目录设置项选文件夹（参数：logs / staging / exports）。</summary>
    [RelayCommand]
    private void BrowseDirectory(string? which)
    {
        var current = which switch
        {
            "logs" => LogsDirectoryInput,
            "staging" => StagingDirectoryInput,
            "exports" => ExportDirectoryInput,
            _ => null,
        };

        var dialog = new OpenFolderDialog
        {
            Title = "选择目录",
            Multiselect = false,
        };

        if (!string.IsNullOrWhiteSpace(current) && Directory.Exists(current))
        {
            dialog.InitialDirectory = current;
        }
        else if (Directory.Exists(AppPaths.LocalRoot))
        {
            dialog.InitialDirectory = AppPaths.LocalRoot;
        }

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        switch (which)
        {
            case "logs":
                LogsDirectoryInput = dialog.FolderName;
                break;
            case "staging":
                StagingDirectoryInput = dialog.FolderName;
                break;
            case "exports":
                ExportDirectoryInput = dialog.FolderName;
                break;
        }
    }

    /// <summary>把三个目录恢复成默认值（%LOCALAPPDATA%\MCModMigrator 下）。</summary>
    [RelayCommand]
    private void ResetDirectories()
    {
        LogsDirectoryInput = AppPaths.DefaultLogsDirectory;
        StagingDirectoryInput = AppPaths.DefaultStagingDirectory;
        ExportDirectoryInput = AppPaths.DefaultExportDirectoryValue;
        ApplyDirectorySettings();
    }

    private void ApplyDirectorySettings()
    {
        _settings.LogsDirectory = AppPaths.Normalize(LogsDirectoryInput);
        _settings.StagingDirectory = AppPaths.Normalize(StagingDirectoryInput);
        _settings.ExportDirectory = AppPaths.Normalize(ExportDirectoryInput);
        _settingsStore.Save(_settings);

        AppPaths.Configure(_settings.LogsDirectory, _settings.StagingDirectory, _settings.ExportDirectory);

        OnPropertyChanged(nameof(LogDirectory));
        OnPropertyChanged(nameof(StagingDirectory));
        OnPropertyChanged(nameof(ExportDirectory));
    }

    partial void OnMaxConcurrencyChanged(int value)
    {
        var clamped = Math.Clamp(value, 1, 16);
        _settings.MaxConcurrency = clamped;
        _settingsStore.Save(_settings);

        if (clamped != value)
        {
            MaxConcurrency = clamped;
        }
    }

    partial void OnUserAgentContactChanged(string? value)
    {
        _settings.UserAgentContact = value;
        _settingsStore.Save(_settings);
        OnPropertyChanged(nameof(UserAgentPreview));
    }

    /// <summary>打开一个目录（或文件所在目录）。</summary>
    [RelayCommand]
    private void OpenPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        var target = path!;
        if (File.Exists(target))
        {
            target = Path.GetDirectoryName(target) ?? target;
        }

        OpenInExplorer(target);
    }

    [RelayCommand]
    private void ResetRedLineNotice()
    {
        _settings.RedLineNoticeAccepted = false;
        _settingsStore.Save(_settings);
        MessageBox.Show("已重置。下次启动会再显示一次「只往目标 mods 目录新增文件」的提示。", "设置", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private async Task LoadModsAsync(GameVersion version)
    {
        Mods.Clear();
        SearchText = string.Empty;
        SourceSummary = version.Summary;

        var modsPath = version.ModsPath.Path;
        ModsPathText = modsPath is null
            ? "该版本没有 mods 目录"
            : $"{modsPath}（{version.ModsPath.Description}）";

        if (modsPath is null || !Directory.Exists(modsPath))
        {
            ModCountText = "0 个 MOD";
            StatusText = "该版本没有 mods 目录";
            _logger.LogInformation("版本 {Version} 没有 mods 目录", version.Id);
            return;
        }

        IsBusy = true;
        IsProgressIndeterminate = true;
        StatusText = "正在读取 jar…";

        try
        {
            var mods = await Task.Run(() => _inspector.InspectDirectory(modsPath));

            // 用户可能在读取过程中切了版本，丢弃过期结果
            if (!ReferenceEquals(SelectedSourceVersion, version))
            {
                return;
            }

            foreach (var mod in mods)
            {
                Mods.Add(new ModItemViewModel(mod));
            }

            var unparsed = mods.Count(static m => !m.IsParsed);
            var noIcon = mods.Count(static m => m.IconBytes is null);
            ModCountText = $"{mods.Count} 个 MOD（无法解析 {unparsed}，无图标 {noIcon}）";
            StatusText = $"已读取 {mods.Count} 个 MOD";
            _logger.LogInformation("已读取 {Count} 个 MOD：{Version}（无法解析 {Unparsed}，无图标 {NoIcon}）", mods.Count, version.Id, unparsed, noIcon);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "读取 mods 目录失败");
            StatusText = $"读取 mods 失败：{ex.Message}";
        }
        finally
        {
            IsBusy = false;
            IsProgressIndeterminate = false;
        }
    }

    private bool FilterMod(object item)
    {
        if (item is not ModItemViewModel mod)
        {
            return false;
        }

        var keyword = SearchText?.Trim();
        if (string.IsNullOrEmpty(keyword))
        {
            return true;
        }

        return mod.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase)
               || mod.FileName.Contains(keyword, StringComparison.OrdinalIgnoreCase)
               || mod.Version.Contains(keyword, StringComparison.OrdinalIgnoreCase)
               || mod.Loader.Contains(keyword, StringComparison.OrdinalIgnoreCase);
    }

    private void UpdateLoaderWarning()
    {
        if (SelectedSourceVersion is null || SelectedTargetVersion is null)
        {
            LoaderWarning = null;
            return;
        }

        if (SelectedSourceVersion.Loader != SelectedTargetVersion.Loader)
        {
            LoaderWarning =
                $"加载器不一致：源版本是 {SelectedSourceVersion.LoaderDisplay}，目标版本是 {SelectedTargetVersion.LoaderDisplay}。" +
                "MOD 无法直接复用，只能导出名单。";
            return;
        }

        if (SelectedSourceVersion.MinecraftVersion is null || SelectedTargetVersion.MinecraftVersion is null)
        {
            LoaderWarning = "有版本读不到 MC 版本号，请点「手动指定 MC 版本」，否则无法匹配。";
            return;
        }

        LoaderWarning = null;
    }

    private void RestoreSelection()
    {
        var source = Versions.FirstOrDefault(v => string.Equals(v.Id, _settings.LastSourceVersionId, StringComparison.OrdinalIgnoreCase))
                     ?? Versions.FirstOrDefault(static v => v.ModsPath.Path is not null);
        var target = Versions.FirstOrDefault(v => string.Equals(v.Id, _settings.LastTargetVersionId, StringComparison.OrdinalIgnoreCase));

        SelectedSourceVersion = source;
        SelectedTargetVersion = target;
    }

    private void SetManualMinecraftVersion(bool isSource)
    {
        var version = isSource ? SelectedSourceVersion : SelectedTargetVersion;
        if (version is null)
        {
            MessageBox.Show("请先选择一个版本。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var window = new TextInputWindow(
            "手动指定 MC 版本",
            $"为版本「{version.Id}」指定 MC 版本号。\n取值会原样传给 Modrinth（例如 1.21.4 / 26.3），不要加前缀。",
            version.MinecraftVersion ?? string.Empty)
        {
            Owner = Application.Current.MainWindow,
        };

        if (window.ShowDialog() != true || string.IsNullOrWhiteSpace(window.InputText))
        {
            return;
        }

        var updated = CloneWithMinecraftVersion(version, window.InputText.Trim());
        _settings.ManualMinecraftVersions[version.Id] = updated.MinecraftVersion!;
        _settingsStore.Save(_settings);

        var index = Versions.IndexOf(version);
        if (index >= 0)
        {
            Versions[index] = updated;
        }

        if (isSource)
        {
            SelectedSourceVersion = updated;
        }
        else
        {
            SelectedTargetVersion = updated;
        }

        StatusText = $"已为「{version.Id}」指定 MC 版本 {updated.MinecraftVersion}";
    }

    private GameVersion ApplyManualMinecraftVersion(GameVersion version)
    {
        if (version.MinecraftVersion is null &&
            _settings.ManualMinecraftVersions.TryGetValue(version.Id, out var manual) &&
            !string.IsNullOrWhiteSpace(manual))
        {
            return CloneWithMinecraftVersion(version, manual);
        }

        return version;
    }

    private static GameVersion CloneWithMinecraftVersion(GameVersion version, string minecraftVersion) => new()
    {
        Id = version.Id,
        DirectoryPath = version.DirectoryPath,
        JsonPath = version.JsonPath,
        MinecraftVersion = minecraftVersion,
        Loader = version.Loader,
        LoaderVersion = version.LoaderVersion,
        InheritsFrom = version.InheritsFrom,
        ModsPath = version.ModsPath,
        Warnings = version.Warnings,
    };

    private static LoaderType? ParseLoader(string? loader) => loader?.ToLowerInvariant() switch
    {
        "fabric" => LoaderType.Fabric,
        "quilt" => LoaderType.Quilt,
        "forge" => LoaderType.Forge,
        "neoforge" => LoaderType.NeoForge,
        "原版" => LoaderType.Vanilla,
        _ => null,
    };

    private static bool IsGameRunning()
    {
        foreach (var name in new[] { "PCL", "PCL2", "javaw" })
        {
            try
            {
                if (Process.GetProcessesByName(name).Length > 0)
                {
                    return true;
                }
            }
            catch (Exception)
            {
                // 查不到就算了
            }
        }

        return false;
    }

    private static void OpenInExplorer(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show($"打不开目录：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static string Sanitize(string value)
        => string.Join('_', value.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries));
}

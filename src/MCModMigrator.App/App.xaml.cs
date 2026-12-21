using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MCModMigrator.App.Services;
using MCModMigrator.App.ViewModels;
using MCModMigrator.App.Views;
using MCModMigrator.Core.Minecraft;
using MCModMigrator.Core.Migration;
using MCModMigrator.Core.Storage;
using Microsoft.Extensions.Logging;

namespace MCModMigrator.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 先按用户设置应用「自定义目录」和「主题」，再建日志/暂存目录
        var startupSettings = new SettingsStore().Load();
        AppPaths.Configure(startupSettings.LogsDirectory, startupSettings.StagingDirectory, startupSettings.ExportDirectory);
        AppPaths.EnsureDirectories();
        AppPaths.CleanStaging();
        AppTheme.Apply(startupSettings.ThemeMode);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception exception)
            {
                AppServices.LoggerFactory.CreateLogger<App>().LogCritical(exception, "未处理的后台异常");
            }
        };

        // 隐藏的诊断开关：只加载各个窗口验证 XAML 能解析，不碰任何文件。
        // 发给别人后可以用它确认「这个 exe 在我机器上到底能不能起来」。
        if (e.Args.Any(static arg => arg.Equals("--ui-smoke", StringComparison.OrdinalIgnoreCase)))
        {
            RunUiSmokeTest();
            return;
        }

        // 隐藏的诊断开关：把主窗口渲染成 PNG，用来核对深色/浅色下的对比度。
        var screenshotArg = e.Args.FirstOrDefault(static arg => arg.StartsWith("--screenshot", StringComparison.OrdinalIgnoreCase));
        if (screenshotArg is not null)
        {
            var path = screenshotArg.Contains('=')
                ? screenshotArg[(screenshotArg.IndexOf('=') + 1)..].Trim('"')
                : Path.Combine(Path.GetTempPath(), "mcmodmigrator-ui.png");

            // 可选：--page=settings 直接截设置页；--nav=collapsed 截折叠后的侧边栏
            var pageArg = e.Args.FirstOrDefault(static arg => arg.StartsWith("--page=", StringComparison.OrdinalIgnoreCase));
            var page = pageArg is null ? null : pageArg[(pageArg.IndexOf('=') + 1)..].Trim('"');

            // --nav=collapsed / --nav=expanded 控制侧边栏折叠状态；--theme=light/dark 强制主题
            var navArg = e.Args.FirstOrDefault(static arg => arg.StartsWith("--nav=", StringComparison.OrdinalIgnoreCase));
            var navMode = navArg is null ? null : navArg[(navArg.IndexOf('=') + 1)..].Trim('"');

            var themeArg = e.Args.FirstOrDefault(static arg => arg.StartsWith("--theme=", StringComparison.OrdinalIgnoreCase));
            var theme = themeArg is null ? null : themeArg[(themeArg.IndexOf('=') + 1)..].Trim('"');

            if (!string.IsNullOrWhiteSpace(theme))
            {
                AppTheme.Apply(theme);
            }

            RunScreenshot(path, page, navMode);
            return;
        }

        // 不用 App.xaml 的 StartupUri：这里显式建主窗口，方便加自检开关和统一异常处理
        var mainWindow = new MainWindow();
        MainWindow = mainWindow;
        mainWindow.Show();
    }

    /// <summary>把主窗口渲染成 PNG（等界面把 MOD 列表加载完再截）。</summary>
    private void RunScreenshot(string outputPath, string? page = null, string? navMode = null)
    {
        var logger = AppServices.LoggerFactory.CreateLogger<App>();
        var window = new MainWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0 };
        MainWindow = window;
        window.Show();

        if (window.DataContext is MainViewModel viewModel)
        {
            if (!string.IsNullOrWhiteSpace(page))
            {
                var target = viewModel.NavigationItems.FirstOrDefault(
                    item => item.Key.Equals(page, StringComparison.OrdinalIgnoreCase));
                if (target is not null)
                {
                    viewModel.SelectedNavigation = target;
                }
            }

            if (!string.IsNullOrWhiteSpace(navMode))
            {
                viewModel.IsNavExpanded = !navMode.Equals("collapsed", StringComparison.OrdinalIgnoreCase);
            }

            logger.LogInformation(
                "截图请求：page={Page} nav={Nav} → selected={Selected} home={Home} migration={Migration} settings={Settings}",
                page ?? "-", navMode ?? "-", viewModel.SelectedNavigation?.Key,
                viewModel.IsHomePage, viewModel.IsMigrationPage, viewModel.IsSettingsPage);
        }

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(9) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            try
            {
                window.UpdateLayout();
                SaveWindowPng(window, outputPath);

                logger.LogInformation("界面截图已保存：{Path}", outputPath);
                Shutdown(0);
            }
            catch (Exception ex)
            {
                logger.LogCritical(ex, "界面截图失败");
                Shutdown(1);
            }
        };

        timer.Start();
    }

    private void RunUiSmokeTest()
    {
        var logger = AppServices.LoggerFactory.CreateLogger<App>();
        try
        {
            var plan = new MigrationPlan
            {
                Source = new GameVersion
                {
                    Id = "源版本（自检）",
                    DirectoryPath = AppContext.BaseDirectory,
                    MinecraftVersion = "1.21.4",
                    Loader = LoaderType.Fabric,
                    LoaderVersion = "0.16.10",
                },
                Target = new GameVersion
                {
                    Id = "目标版本（自检）",
                    DirectoryPath = AppContext.BaseDirectory,
                    MinecraftVersion = "1.21.4",
                    Loader = LoaderType.Fabric,
                    LoaderVersion = "0.16.10",
                },
                TargetModsPath = Path.Combine(AppContext.BaseDirectory, "自检用-mods"),
            };

            plan.Items.Add(new MigrationPlanItem
            {
                SourceFileName = "sodium-fabric-mc1.21.4-0.6.5.jar",
                Status = MigrationStatus.Ready,
                Selected = true,
                ProjectTitle = "Sodium",
                Resolved = new ResolvedDownload
                {
                    VersionId = "self-check",
                    ProjectId = "AANobbMI",
                    FileName = "sodium-fabric-mc1.21.4-0.6.5.jar",
                    Url = "https://example.invalid/",
                    Sha1 = new string('0', 40),
                    Size = 1024 * 512,
                },
            });
            plan.Items.Add(new MigrationPlanItem
            {
                SourceFileName = "create-1.21.1-6.0.6-local.jar",
                Status = MigrationStatus.LocalBuild,
                Selected = false,
                Reason = "自检条目",
            });

            var planWindow = new PlanWindow { DataContext = new PlanViewModel(plan) };
            planWindow.Show();
            planWindow.UpdateLayout();
            SaveWindowPng(planWindow, Path.Combine(Path.GetTempPath(), "mcm-plan.png"));

            var report = new MigrationReport
            {
                StartedAt = DateTimeOffset.Now,
                FinishedAt = DateTimeOffset.Now,
                TargetModsPath = plan.TargetModsPath,
                PlanSummary = plan.Summary,
            };
            report.Entries.Add(new ReportEntry
            {
                SourceFileName = "sodium-fabric-mc1.21.4-0.6.5.jar",
                Status = MigrationStatus.Ready,
                Message = "自检条目",
            });

            var reportWindow = new ReportWindow { DataContext = new ReportViewModel(report) };
            reportWindow.Show();
            reportWindow.UpdateLayout();
            SaveWindowPng(reportWindow, Path.Combine(Path.GetTempPath(), "mcm-report.png"));

            planWindow.Close();
            reportWindow.Close();

            logger.LogInformation("UI 自检通过：MainWindow / PlanWindow / ReportWindow 均可加载");
            Shutdown(0);
        }
        catch (Exception ex)
        {
            logger.LogCritical(ex, "UI 自检失败");
            Shutdown(1);
        }
    }

    /// <summary>把窗口渲染成 PNG（诊断用，核对深色/浅色下的对比度）。</summary>
    private static void SaveWindowPng(Window window, string path)
    {
        window.UpdateLayout();

        var width = (int)Math.Max(window.ActualWidth, 100);
        var height = (int)Math.Max(window.ActualHeight, 100);
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(window);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        AppServices.LoggerFactory.CreateLogger<App>().LogError(e.Exception, "界面线程未处理异常");

        MessageBox.Show(
            $"发生了未处理的错误：{e.Exception.Message}\n\n日志目录：{AppPaths.LogsDirectory}",
            "MCModMigrator 出错",
            MessageBoxButton.OK,
            MessageBoxImage.Error);

        // 不让一个界面异常直接把窗口弄崩，用户还能继续操作或去看日志
        e.Handled = true;
    }
}

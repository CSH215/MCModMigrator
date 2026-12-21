using MCModMigrator.App.ViewModels;
using MCModMigrator.Core.Logging;
using MCModMigrator.Core.Storage;
using Microsoft.Extensions.Logging;

namespace MCModMigrator.App.Services;

/// <summary>极简服务定位器：这个工具的依赖关系很浅，不值得引入 DI 容器。</summary>
public static class AppServices
{
    private static SimpleLoggerFactory? _loggerFactory;

    public static SimpleLoggerFactory LoggerFactory =>
        _loggerFactory ??= LoggingSetup.Create(AppPaths.LogsDirectory, LogLevel.Information);

    public static MainViewModel CreateMainViewModel()
    {
        AppPaths.EnsureDirectories();

        var settingsStore = new SettingsStore();
        var settings = settingsStore.Load();

        return new MainViewModel(settings, settingsStore, LoggerFactory);
    }
}

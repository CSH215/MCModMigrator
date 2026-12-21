using System.Text;
using Microsoft.Extensions.Logging;

namespace MCModMigrator.Core.Logging;

/// <summary>
/// 极简 <see cref="ILoggerFactory"/> 实现。
/// 之所以自己写：依赖原则只允许 <c>Microsoft.Extensions.Logging.Abstractions</c>，
/// 而 <c>LoggerFactory</c> 本体在另一个包里。
/// </summary>
public sealed class SimpleLoggerFactory : ILoggerFactory
{
    private readonly List<ILoggerProvider> _providers = new();
    private readonly Dictionary<string, ILogger> _loggers = new(StringComparer.Ordinal);
    private readonly object _sync = new();
    private bool _disposed;

    public void AddProvider(ILoggerProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        lock (_sync)
        {
            _providers.Add(provider);
            _loggers.Clear();
        }
    }

    public ILogger CreateLogger(string categoryName)
    {
        lock (_sync)
        {
            if (_loggers.TryGetValue(categoryName, out var existing))
            {
                return existing;
            }

            var logger = new CompositeLogger(_providers.ToArray(), categoryName);
            _loggers[categoryName] = logger;
            return logger;
        }
    }

    /// <summary>按分类名建强类型 logger（<c>LoggerFactoryExtensions.CreateLogger&lt;T&gt;</c> 在 Abstractions 里不一定可用，这里自带一个）。</summary>
    public ILogger<T> CreateLogger<T>() => new Logger<T>(this);

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            foreach (var provider in _providers)
            {
                try
                {
                    provider.Dispose();
                }
                catch (Exception)
                {
                    // 关日志自己不能再抛
                }
            }

            _providers.Clear();
            _loggers.Clear();
        }
    }
}

/// <summary>把日志同时分发到所有 provider。</summary>
internal sealed class CompositeLogger : ILogger
{
    private readonly ILoggerProvider[] _providers;
    private readonly string _category;
    private ILogger[]? _loggers;

    public CompositeLogger(ILoggerProvider[] providers, string category)
    {
        _providers = providers;
        _category = category;
    }

    private ILogger[] Loggers => _loggers ??= _providers.Select(p => p.CreateLogger(_category)).ToArray();

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None && Loggers.Any(l => l.IsEnabled(logLevel));

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (logLevel == LogLevel.None)
        {
            return;
        }

        foreach (var logger in Loggers)
        {
            if (logger.IsEnabled(logLevel))
            {
                logger.Log(logLevel, eventId, state, exception, formatter);
            }
        }
    }
}

/// <summary>
/// 文件日志：<c>%LOCALAPPDATA%\MCModMigrator\logs\mcmodmigrator-yyyyMMdd.log</c>，UTF-8 带 BOM（别人用记事本打开不乱码）。
/// 出问题时用户只要点界面上的「打开日志文件夹」。
/// </summary>
public sealed class FileLoggerProvider : ILoggerProvider
{
    private readonly StreamWriter? _writer;
    private readonly object _sync = new();

    public FileLoggerProvider(string directory, string fileNamePrefix = "mcmodmigrator", LogLevel minimumLevel = LogLevel.Information)
    {
        MinimumLevel = minimumLevel;

        try
        {
            Directory.CreateDirectory(directory);
            LogFilePath = Path.Combine(directory, $"{fileNamePrefix}-{DateTime.Now:yyyyMMdd}.log");
            var stream = new FileStream(LogFilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            _writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true)) { AutoFlush = true };
        }
        catch (Exception)
        {
            _writer = null;
        }
    }

    public string? LogFilePath { get; }

    public LogLevel MinimumLevel { get; }

    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

    internal void Write(LogLevel level, string category, string message, Exception? exception)
    {
        if (_writer is null)
        {
            return;
        }

        var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{LevelText(level)}] {category}: {message}";
        lock (_sync)
        {
            try
            {
                _writer.WriteLine(line);
                if (exception is not null)
                {
                    _writer.WriteLine(exception.ToString());
                }
            }
            catch (Exception)
            {
                // 写日志失败不能影响主流程
            }
        }
    }

    internal static string LevelText(LogLevel level) => level switch
    {
        LogLevel.Trace => "TRACE",
        LogLevel.Debug => "DEBUG",
        LogLevel.Information => "INFO",
        LogLevel.Warning => "WARN",
        LogLevel.Error => "ERROR",
        LogLevel.Critical => "CRIT",
        _ => "NONE",
    };

    public void Dispose()
    {
        lock (_sync)
        {
            try
            {
                _writer?.Dispose();
            }
            catch (Exception)
            {
                // ignore
            }
        }
    }
}

/// <summary>控制台日志（CLI 用）。</summary>
public sealed class ConsoleLoggerProvider : ILoggerProvider
{
    public ConsoleLoggerProvider(LogLevel minimumLevel = LogLevel.Information)
    {
        MinimumLevel = minimumLevel;
    }

    public LogLevel MinimumLevel { get; }

    public ILogger CreateLogger(string categoryName) => new ConsoleLogger(this, categoryName);

    public void Dispose()
    {
    }
}

internal sealed class FileLogger : ILogger
{
    private readonly FileLoggerProvider _provider;
    private readonly string _category;

    public FileLogger(FileLoggerProvider provider, string category)
    {
        _provider = provider;
        _category = category;
    }

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None && logLevel >= _provider.MinimumLevel;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (!IsEnabled(logLevel))
        {
            return;
        }

        var message = formatter(state, exception);
        _provider.Write(logLevel, _category, message, exception);
    }
}

internal sealed class ConsoleLogger : ILogger
{
    private readonly ConsoleLoggerProvider _provider;
    private readonly string _category;

    public ConsoleLogger(ConsoleLoggerProvider provider, string category)
    {
        _provider = provider;
        _category = category;
    }

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None && logLevel >= _provider.MinimumLevel;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (!IsEnabled(logLevel))
        {
            return;
        }

        var message = formatter(state, exception);
        Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] [{FileLoggerProvider.LevelText(logLevel)}] {_category}: {message}");
        if (exception is not null)
        {
            Console.WriteLine(exception);
        }
    }
}

/// <summary>日志工厂的装配入口。</summary>
public static class LoggingSetup
{
    /// <summary>建一个「文件 + 可选控制台」的日志工厂。</summary>
    public static SimpleLoggerFactory Create(string logDirectory, LogLevel minimumLevel = LogLevel.Information, bool alsoConsole = false)
    {
        var factory = new SimpleLoggerFactory();
        factory.AddProvider(new FileLoggerProvider(logDirectory, minimumLevel: minimumLevel));
        if (alsoConsole)
        {
            factory.AddProvider(new ConsoleLoggerProvider(minimumLevel));
        }

        return factory;
    }
}

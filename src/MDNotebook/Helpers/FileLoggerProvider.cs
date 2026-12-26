using System.Text;
using Com.MdNotebook.Core.Services;
using Microsoft.Extensions.Logging;

namespace Com.MdNotebook.App.Helpers;

/// <summary>
/// Minimal rolling file logger so released builds keep a diagnostic trail without
/// depending on the debugger. Note contents are never logged by the app itself.
/// </summary>
public sealed class FileLoggerProvider : ILoggerProvider
{
    private readonly string _directory;
    private readonly Lock _writeLock = new();

    public FileLoggerProvider(string directory)
    {
        _directory = directory;

        try
        {
            LogRetention.Purge(directory, DateTime.Now);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 清不掉舊記錄不影響啟動。
        }
    }

    public ILogger CreateLogger(string categoryName) => new FileLogger(_directory, categoryName, _writeLock);

    public void Dispose()
    {
    }

    private sealed class FileLogger(string directory, string category, Lock writeLock) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            var builder = new StringBuilder()
                .Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"))
                .Append(" [").Append(logLevel).Append("] ")
                .Append(category).Append(": ")
                .Append(formatter(state, exception));

            if (exception is not null)
            {
                builder.AppendLine().Append(exception);
            }

            var path = Path.Combine(directory, $"app-{DateTime.Now:yyyyMMdd}.log");
            lock (writeLock)
            {
                try
                {
                    Directory.CreateDirectory(directory);
                    File.AppendAllText(path, builder.AppendLine().ToString(), Encoding.UTF8);
                }
                catch
                {
                    // Logging must never take the application down.
                }
            }
        }
    }
}

using Microsoft.Extensions.Logging;

namespace Com.MdNotebook.Cli;

/// <summary>
/// Core services log and swallow indexing failures; this surfaces them and lets
/// the command fail instead of printing an empty result.
/// </summary>
public sealed class ErrorWriterLogger<T> : ILogger<T>
{
    private readonly TextWriter _writer;

    public ErrorWriterLogger(TextWriter writer)
    {
        _writer = writer;
    }

    public bool HasErrors { get; private set; }

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel is >= LogLevel.Warning and < LogLevel.None;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        ArgumentNullException.ThrowIfNull(formatter);
        if (!IsEnabled(logLevel))
        {
            return;
        }

        HasErrors |= logLevel >= LogLevel.Error;
        var message = formatter(state, exception);
        _writer.WriteLine(exception is null ? message : $"{message}：{exception.Message}");
    }
}

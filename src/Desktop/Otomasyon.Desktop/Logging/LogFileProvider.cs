using Microsoft.Extensions.Logging;

namespace Otomasyon.Desktop.Logging;

/// <summary>
/// The log of the program: a file a day in the folder, an entry a line, its exception below it. It never holds anybody up and never throws. It writes what it is
/// given: that no password, token or page content is among it is the matter of whoever logs.
/// </summary>
public sealed class LogFileProvider : ILoggerProvider
{
    private readonly TimeProvider clock;
    private readonly LogWriter writer;

    public LogFileProvider(string folder, TimeProvider? clock = null)
    {
        this.clock = clock ?? TimeProvider.System;
        writer = new LogWriter(folder, this.clock);

        // Environment.Exit, which the updater ends the program with, leaves out every Dispose.
        AppDomain.CurrentDomain.ProcessExit += OnExit;
    }

    public ILogger CreateLogger(string categoryName) => new Logger(categoryName, clock, writer);

    /// <summary>For a program that is about to die: waits until everything said so far is written, a short while at most.</summary>
    public void WriteOut() => writer.WriteOut();

    public void Dispose()
    {
        AppDomain.CurrentDomain.ProcessExit -= OnExit;
        writer.Dispose();
    }

    private void OnExit(object? sender, EventArgs e) => WriteOut();

    private sealed class Logger(string category, TimeProvider clock, LogWriter writer) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            string message;
            try
            {
                message = formatter(state, exception) ?? "";
            }
            catch (Exception failure)
            {
                message = $"({failure.GetType()} while the message was put into words)";
            }

            writer.Add(new LogEntry(clock.GetLocalNow(), logLevel, category, message, exception));
        }
    }
}

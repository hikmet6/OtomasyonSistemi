using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using Otomasyon.Desktop.Tabs;

namespace Otomasyon.Desktop.Logging;

/// <summary>
/// What nobody caught. All of it goes to the log. After an error on the thread of the window the program goes on, and the status bar hears of it; one on any other
/// thread ends the program, there only the log can still be written out.
/// </summary>
public sealed class UnhandledErrors : IDisposable
{
    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(2);

    private readonly Dispatcher ui;
    private readonly ILogger<UnhandledErrors> logger;
    private readonly Action writeOut;
    private readonly TimeProvider clock;
    private long? raisedAt;

    /// <param name="writeOut">Returns when all that was logged is written: the program is about to end.</param>
    public UnhandledErrors(Dispatcher ui, ILogger<UnhandledErrors> logger, Action writeOut, TimeProvider? clock = null)
    {
        this.ui = ui;
        this.logger = logger;
        this.writeOut = writeOut;
        this.clock = clock ?? TimeProvider.System;
        ui.UnhandledException += OnUi;
        AppDomain.CurrentDomain.UnhandledException += OnOtherThread;
        TaskScheduler.UnobservedTaskException += OnLostTask;
    }

    /// <summary>
    /// On the thread of the window: something went wrong there, and the program went on. Not again within two seconds: should what the listener shows be what
    /// fails, showing it once more would only go round in a circle.
    /// </summary>
    public event Action? Raised;

    public void Dispose()
    {
        ui.UnhandledException -= OnUi;
        AppDomain.CurrentDomain.UnhandledException -= OnOtherThread;
        TaskScheduler.UnobservedTaskException -= OnLostTask;
    }

    private void OnUi(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true; // Before anything else: what goes wrong from here on must not end the program either.
        Log(LogLevel.Error, e.Exception, "An error on the thread of the window that nobody caught; the program goes on");
        if (raisedAt is { } before && clock.GetElapsedTime(before) < Quiet)
        {
            return;
        }

        raisedAt = clock.GetTimestamp();
        try
        {
            Raised?.Invoke();
        }
        catch (Exception exception)
        {
            Log(LogLevel.Error, exception, "The error could not be shown");
        }
    }

    private void OnOtherThread(object sender, UnhandledExceptionEventArgs e)
    {
        Log(LogLevel.Critical, e.ExceptionObject as Exception, "An error that nobody caught; the program ends");
        writeOut();
    }

    /// <summary>
    /// .NET says this much later, and not whose work it was. It may have been a page's, whose errors can quote what somebody typed: so only the kind of the error
    /// and its place are written, as for everything else a page fails at. No tab is called broken for it.
    /// </summary>
    private void OnLostTask(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        e.SetObserved();
        Write(() => PageFaults.WriteLost(logger, e.Exception));
    }

    private void Log(LogLevel level, Exception? exception, string message) => Write(() => logger.Log(level, exception, "{Message}", message));

    private static void Write(Action write)
    {
        try
        {
            write();
        }
        catch (Exception)
        {
            // A log that fails must not make an error of its own out of this one.
        }
    }
}

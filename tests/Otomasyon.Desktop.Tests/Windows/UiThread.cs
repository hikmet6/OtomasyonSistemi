using System.Windows.Threading;

namespace Otomasyon.Desktop.Tests.Windows;

/// <summary>
/// A thread as the window has it in the program: an apartment of its own and a dispatcher that runs until the end of the test. It stands on the desktop of whoever
/// runs the tests, as every program does. Somebody may be working there, so a test that shows a window or takes the keyboard is explicit: it runs only when it is
/// asked for.
/// </summary>
public sealed class UiThread : IDisposable
{
    private readonly Thread thread;

    public UiThread()
    {
        var running = new TaskCompletionSource<Dispatcher>();
        thread = new Thread(() =>
        {
            running.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        })
        { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Dispatcher = running.Task.GetAwaiter().GetResult();
    }

    public Dispatcher Dispatcher { get; }

    public void Run(Action work) => Dispatcher.Invoke(work);

    public T Run<T>(Func<T> work) => Dispatcher.Invoke(work);

    /// <summary>Everything that waited for the thread until now has had its turn.</summary>
    public void Settle() => Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);

    public void Dispose()
    {
        Dispatcher.InvokeShutdown();
        thread.Join();
    }
}

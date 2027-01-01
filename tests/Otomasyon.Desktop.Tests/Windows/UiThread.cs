using System.Windows.Threading;

namespace Otomasyon.Desktop.Tests.Windows;

/// <summary>A thread as the window has it in the program: an apartment of its own and a dispatcher that runs until the end of the test.</summary>
internal sealed class UiThread : IDisposable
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
        Dispatcher = running.Task.Result;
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

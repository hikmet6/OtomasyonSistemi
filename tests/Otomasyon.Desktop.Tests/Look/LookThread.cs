using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Otomasyon.Desktop.Tests.Look;

/// <summary>
/// The one thread the tests of the look make their elements on. WPF wants a single-threaded apartment with a dispatcher, which no thread of the
/// test runner is, and an element belongs to the thread it was made on.
/// </summary>
internal static class LookThread
{
    private static readonly Dispatcher Dispatcher = Start();

    public static Task RunAsync(Action work) => Dispatcher.InvokeAsync(work).Task;

    public static Task<T> RunAsync<T>(Func<T> work) => Dispatcher.InvokeAsync(work).Task;

    /// <summary>What is awaited goes on on this thread, and other tests come to their turn meanwhile.</summary>
    public static Task RunAsync(Func<Task> work) => Dispatcher.InvokeAsync(work).Task.Unwrap();

    /// <summary>Lets what is waiting on this thread run, in the middle of a test on it.</summary>
    public static void DoEvents() => Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static Dispatcher Start()
    {
        var started = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() =>
        {
            // Every new element of a process begins with the scale that was named first in it. Without this it would be that of whichever test runs first.
            VisualTreeHelper.SetRootDpi(new Border(), new DpiScale(1, 1));
            started.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        }) { IsBackground = true, Name = "Look" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return started.Task.GetAwaiter().GetResult();
    }
}

using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Otomasyon.Desktop.Start;

/// <summary>
/// One program per Windows session and data folder: a second start has the first show itself, and ends. All of it hangs on things of Windows that vanish
/// with the program that made them, so one that died stands in nobody's way.
/// </summary>
public sealed partial class SingleInstance : IDisposable
{
    /// <summary>A second start waits this long for the first to show itself or to be gone. Closing signs everybody out on the server first (up to 3 s).</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private const int AnyProgram = -1;

    private readonly Mutex place;
    private readonly EventWaitHandle call;
    private readonly EventWaitHandle answer;
    private readonly ManualResetEvent leave = new(false);
    private readonly TaskCompletionSource<bool> decided = new();
    private readonly Thread holder;
    private RegisteredWaitHandle? calls;
    private volatile bool left;

    private SingleInstance(string name)
    {
        place = new Mutex(false, name + ".place");
        call = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".call");
        answer = new EventWaitHandle(false, EventResetMode.ManualReset, name + ".answer");

        // The place belongs to the thread that took it, and only that one can give it back: so it has a thread of its own, and the rest of the class none to mind.
        holder = new Thread(Hold) { IsBackground = true, Name = "Single instance" };
        holder.Start();
    }

    /// <summary>
    /// This program as the only one of the folder, which has to be there (<see cref="DataFolder.Prepare"/>). Null: another one is open and was asked to show
    /// itself, so this one ends. Waits while the other one is just closing, and then takes its place.
    /// </summary>
    public static SingleInstance? Start(string dataFolder)
    {
        SingleInstance instance;
        try
        {
            instance = new SingleInstance($@"Local\Otomasyon.Desktop.{FolderIdentity.Of(dataFolder)}");
        }
        catch (UnauthorizedAccessException)
        {
            return null; // The other one runs with the rights of an administrator: it is there, but cannot be called from here.
        }

        if (instance.decided.Task.Result)
        {
            return instance;
        }

        instance.Dispose();
        return null;
    }

    /// <summary>
    /// From now on a second start is answered: <paramref name="show"/> runs on the thread of the window and brings it to the front. False from it: there is no
    /// window any more, the program is closing. A second start that came before this is not lost, it is answered now.
    /// </summary>
    public void Answer(Dispatcher ui, Func<bool> show) =>
        calls = ThreadPool.RegisterWaitForSingleObject(
            call,
            (_, _) => ui.BeginInvoke(() =>
            {
                if (!left && show())
                {
                    answer.Set();
                }
            }),
            state: null,
            Timeout.Infinite,
            executeOnlyOnce: false);

    public void Dispose()
    {
        left = true;
        calls?.Unregister(null);
        leave.Set();
        holder.Join();
        place.Dispose();
        call.Dispose();
        answer.Dispose();
        leave.Dispose();
    }

    private void Hold()
    {
        var first = IsFree(TimeSpan.Zero);
        if (!first)
        {
            // Before the call: Windows lets a program come to the front only if the person is at it, and that is this one, just started, not the one called.
            AllowSetForegroundWindow(AnyProgram);
            answer.Reset();
            call.Set();
            first = IsFree(Patience);
        }

        decided.SetResult(first);
        if (first)
        {
            leave.WaitOne();
            place.ReleaseMutex();
        }
    }

    /// <summary>True when the place is this program's now. An answer of the other one ends the wait.</summary>
    private bool IsFree(TimeSpan patience)
    {
        try
        {
            return WaitHandle.WaitAny([place, answer], patience) == 0;
        }
        catch (AbandonedMutexException)
        {
            return true; // Whoever had it died without giving it back.
        }
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(int processId);
}

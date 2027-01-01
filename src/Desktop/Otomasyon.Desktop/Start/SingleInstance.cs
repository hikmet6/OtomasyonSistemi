using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Otomasyon.Desktop.Start;

/// <summary>What became of the program that was there before. Only after the first of them is there nothing to tell the person.</summary>
public enum OtherInstance
{
    /// <summary>It has come to the front.</summary>
    Shown,

    /// <summary>It was called and did not answer.</summary>
    NoAnswer,

    /// <summary>It runs with the rights of an administrator, and so cannot be called from here.</summary>
    NoRight,
}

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
    private readonly TaskCompletionSource<OtherInstance?> decided = new();
    private readonly TimeSpan patience;
    private readonly Func<int, bool> letToFront;
    private readonly Thread holder;
    private RegisteredWaitHandle? calls;
    private volatile bool left;

    private SingleInstance(string name, TimeSpan patience, Func<int, bool> letToFront)
    {
        this.patience = patience;
        this.letToFront = letToFront;
        place = new Mutex(false, name + ".place");
        call = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".call");
        answer = new EventWaitHandle(false, EventResetMode.ManualReset, name + ".answer");

        // The place belongs to the thread that took it, and only that one can give it back: so it has a thread of its own, and the rest of the class none to mind.
        holder = new Thread(Hold) { IsBackground = true, Name = "Single instance" };
        holder.Start();
    }

    /// <summary>
    /// This program as the only one of the folder, which has to be there (<see cref="DataFolder.Prepare"/>). Null: another one is open, <paramref name="other"/>
    /// says what became of it, and this one ends. Waits while the other one is just closing, and then takes its place.
    /// </summary>
    public static SingleInstance? Start(string dataFolder, out OtherInstance? other) => Start(dataFolder, Patience, AllowSetForegroundWindow, out other);

    internal static SingleInstance? Start(string dataFolder, TimeSpan patience, Func<int, bool> letToFront, out OtherInstance? other)
    {
        SingleInstance instance;
        try
        {
            instance = new SingleInstance($@"Local\Otomasyon.Desktop.{FolderIdentity.Of(dataFolder)}", patience, letToFront);
        }
        catch (UnauthorizedAccessException)
        {
            other = OtherInstance.NoRight;
            return null;
        }

        other = instance.decided.Task.Result;
        if (other is null)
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
        if (left)
        {
            return;
        }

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
        var other = TryTake(TimeSpan.Zero);
        if (other is not null)
        {
            // Before the call: Windows lets a program come to the front only if the person is at it, and that is this one, just started, not the one called.
            letToFront(AnyProgram);
            answer.Reset();
            call.Set();
            other = TryTake(patience);
        }

        decided.SetResult(other);
        if (other is null)
        {
            leave.WaitOne();
            place.ReleaseMutex();
        }
    }

    /// <summary>Null when the place is this program's now. An answer of the other one ends the wait.</summary>
    private OtherInstance? TryTake(TimeSpan wait)
    {
        try
        {
            return WaitHandle.WaitAny([place, answer], wait) switch
            {
                0 => null,
                1 => OtherInstance.Shown,
                _ => OtherInstance.NoAnswer,
            };
        }
        catch (AbandonedMutexException)
        {
            return null; // Whoever had it died without giving it back.
        }
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(int processId);
}

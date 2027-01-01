using System.Collections.Concurrent;
using Otomasyon.Desktop.Core;

namespace Otomasyon.Desktop.Tests.Core;

/// <summary>The thread of the window without a window: it runs what it is given one after the other, and an await on it comes back to it.</summary>
internal sealed class UiPump : IUiThread, IDisposable
{
    /// <summary>Far beyond what a test takes: one that waits for what never comes fails by itself and does not hold up the others.</summary>
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(1);

    private readonly BlockingCollection<Action> work = [];
    private readonly ConcurrentQueue<Exception> failures = [];
    private readonly Thread thread;

    public UiPump()
    {
        thread = new Thread(Run) { IsBackground = true, Name = "UI thread of a test" };
        thread.Start();
    }

    public bool IsCurrent => Thread.CurrentThread == thread;

    public void Post(Action action) => work.Add(action);

    /// <summary>Runs a test on the thread, as the program runs. What was handed over to the thread and failed there fails the test too.</summary>
    public async Task RunAsync(Func<Task> test)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(async () =>
        {
            try
            {
                await test();
                await IdleAsync();
                done.SetResult();
            }
            catch (Exception exception)
            {
                done.SetException(exception);
            }
        });
        await done.Task.WaitAsync(Limit);
        if (!failures.IsEmpty)
        {
            throw new AggregateException(failures);
        }
    }

    /// <summary>On the thread: lets everything run that was handed over, and what that hands over in its turn.</summary>
    public async Task IdleAsync()
    {
        do
        {
            await Task.Yield();
        }
        while (work.Count > 0);
    }

    public void Dispose()
    {
        work.CompleteAdding();
        if (thread.Join(Limit))
        {
            work.Dispose();
        }
    }

    private void Run()
    {
        SynchronizationContext.SetSynchronizationContext(new Context(this));
        foreach (var action in work.GetConsumingEnumerable())
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                failures.Enqueue(exception);
            }
        }
    }

    private sealed class Context(UiPump pump) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object? state)
        {
            // A continuation that comes when the test is over has nobody left to run it.
            if (!pump.work.IsAddingCompleted)
            {
                pump.Post(() => callback(state));
            }
        }

        public override SynchronizationContext CreateCopy() => this;
    }
}

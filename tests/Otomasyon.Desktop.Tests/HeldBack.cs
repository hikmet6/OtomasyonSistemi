using System.Collections.Concurrent;
using System.Diagnostics;
using System.Windows.Threading;

namespace Otomasyon.Desktop.Tests;

/// <summary>
/// What other threads hand over to this one because of an action, kept until the test lets it go: as if they were busy for that long. No other test may run
/// meanwhile, since its work would be held up too, or taken for that of this one.
/// </summary>
internal sealed class HeldBack : IDisposable
{
    public const string Collection = "Holds back what other threads hand over";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private readonly ConcurrentQueue<(DispatcherOperation Operation, DispatcherPriority Priority)> held = [];

    private HeldBack()
    {
    }

    /// <summary>Returns when something has come and is held. This thread stands still until then, so that nothing of it can run.</summary>
    public static HeldBack From(Action action)
    {
        var back = new HeldBack();
        var ui = Dispatcher.CurrentDispatcher;
        ui.Hooks.OperationPosted += Hold;
        try
        {
            action();
            var clock = Stopwatch.StartNew();
            while (back.held.IsEmpty)
            {
                Assert.True(clock.Elapsed < Patience, "No other thread has handed anything over.");
                Thread.Sleep(1);
            }
        }
        finally
        {
            ui.Hooks.OperationPosted -= Hold;
        }

        return back;

        void Hold(object sender, DispatcherHookEventArgs e)
        {
            if (!ui.CheckAccess())
            {
                var priority = e.Operation.Priority;
                e.Operation.Priority = DispatcherPriority.Inactive;
                back.held.Enqueue((e.Operation, priority));
            }
        }
    }

    public void LetGo()
    {
        while (held.TryDequeue(out var one))
        {
            one.Operation.Priority = one.Priority;
        }
    }

    public void Dispose() => LetGo();
}

[CollectionDefinition(HeldBack.Collection, DisableParallelization = true)]
public sealed class HeldBackGroup;

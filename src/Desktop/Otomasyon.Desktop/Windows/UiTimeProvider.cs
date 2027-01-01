using System.Windows.Threading;

namespace Otomasyon.Desktop.Windows;

/// <summary>
/// The clock of the shared screens and services: its timers call back on the thread of the window (ADR 0036). In the browser, for which they were written,
/// there is no other. Everything else is the clock of the computer.
/// </summary>
public sealed class UiTimeProvider(Dispatcher ui) : TimeProvider
{
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return new UiTimer(ui, () => callback(state), dueTime, period);
    }

    private sealed class UiTimer : ITimer
    {
        private readonly Dispatcher ui;
        private readonly Action callback;
        private readonly ExecutionContext? context = ExecutionContext.Capture();
        private readonly Lock gate = new();
        private ITimer? ticks;
        private object? setting;
        private bool posted;
        private bool disposed;
        private int running;
        private TaskCompletionSource? ended;

        public UiTimer(Dispatcher ui, Action callback, TimeSpan dueTime, TimeSpan period)
        {
            this.ui = ui;
            this.callback = callback;
            Change(dueTime, period);
        }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (gate)
            {
                if (disposed)
                {
                    return false;
                }

                // Every setting has a timer of its own, and a mark its ticks carry: one of an earlier setting that is still on its way then counts for nothing.
                // Made before the old one goes: a time that is not allowed throws here, and nothing has changed.
                var mark = new object();
                var next = System.CreateTimer(_ => Tick(mark), null, dueTime, period);
                ticks?.Dispose();
                (ticks, setting, posted) = (next, mark, false);
                return true;
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                ticks?.Dispose();
                (setting, disposed) = (null, true);
            }
        }

        /// <summary>Ends when no callback runs any more, as with the timers of the computer: called from another thread, one may be at work just now.</summary>
        public ValueTask DisposeAsync()
        {
            Dispose();
            lock (gate)
            {
                if (running == 0)
                {
                    return ValueTask.CompletedTask;
                }

                ended ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                return new ValueTask(ended.Task);
            }
        }

        /// <summary>On a thread of the pool. It posts and never waits: the window may be waiting for a lock that somebody holds who changes this timer.</summary>
        private void Tick(object mark)
        {
            lock (gate)
            {
                // One at a time: what a busy window missed does not come in a heap afterwards.
                if (mark != setting || posted)
                {
                    return;
                }

                posted = true;
            }

            if (context is null)
            {
                ui.BeginInvoke(() => Run(mark));
            }
            else
            {
                ExecutionContext.Run(context, _ => ui.BeginInvoke(() => Run(mark)), null);
            }
        }

        private void Run(object mark)
        {
            lock (gate)
            {
                if (mark != setting)
                {
                    return; // Changed or disposed while this tick waited for its turn.
                }

                posted = false;
                running++;
            }

            try
            {
                callback();
            }
            finally
            {
                lock (gate)
                {
                    if (--running == 0)
                    {
                        ended?.SetResult();
                    }
                }
            }
        }
    }
}

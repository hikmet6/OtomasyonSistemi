using Otomasyon.Desktop.Core;
using Otomasyon.Desktop.Core.Live;
using Otomasyon.IntegrationTests;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Live;

namespace Otomasyon.Desktop.Tests.Core;

/// <summary>
/// The live signals of a tab in every order six things can happen in. What a tab has missed follows from its connection, from when a person saw it
/// and from when <see cref="LiveUpdates"/> last read; the order nobody thought of is the one that leaves old numbers on a screen.
/// </summary>
public sealed class LiveOrdersTests
{
    private const int Length = 6;

    private enum Step
    {
        /// <summary>A second passes: half of the time in which the screens drop another reading.</summary>
        Wait,

        Connect,

        Cut,

        /// <summary>Something changes on the server, which tells those who are connected.</summary>
        Change,

        ShowOrHide,

        LockOrOpen,

        /// <summary>The page is loaded anew, as after a crash.</summary>
        Load,

        /// <summary>A look at another tab, and something changes meanwhile.</summary>
        LookAway,
    }

    [Fact]
    public void Whatever_the_order_no_screen_keeps_what_is_out_of_date_and_none_reads_without_a_reason()
    {
        var steps = Enum.GetValues<Step>();
        List<string> wrong = [];
        for (var number = 0; number < Math.Pow(steps.Length, Length); number++)
        {
            var order = new Step[Length];
            for (var (place, rest) = (0, number); place < Length; place++, rest /= steps.Length)
            {
                order[place] = steps[rest % steps.Length];
            }

            if (new Tab().Live(order) is { } problem)
            {
                wrong.Add($"{string.Join(", ", order)}: {problem}");
            }
        }

        Assert.True(wrong.Count == 0, $"{wrong.Count} orders, among them{Environment.NewLine}{string.Join(Environment.NewLine, wrong.Take(5))}");
    }

    private sealed class Tab
    {
        private readonly ManualTimeProvider clock = new();
        private readonly WorkspaceLive line;
        private FakeLine connection = null!;
        private TabLiveTransport page = null!;
        private bool open = true;
        private bool shown = true;
        private bool firstConnect;
        private string? problem;

        // What the server has, and what the page has read of it.
        private int now;
        private int read;

        // Whether something may have passed the page by since it read.
        private bool mayBeOld;

        public Tab()
        {
            line = new WorkspaceLive(() => connection = new FakeLine(), new SameThread());
            _ = line.StartAsync();
            Load();
        }

        private bool IsAway => line.State is LiveConnectionState.Reconnecting or LiveConnectionState.Disconnected;

        /// <returns>What is wrong in the end, when a person sees the tab and the connection is there.</returns>
        public string? Live(Step[] order)
        {
            foreach (var step in order)
            {
                Do(step);
            }

            if (!open)
            {
                Do(Step.LockOrOpen);
            }

            Do(Step.Connect);
            if (!shown)
            {
                Do(Step.ShowOrHide);
            }

            clock.Advance(TimeSpan.FromMinutes(1));
            return problem ?? (read == now ? null : $"it shows {read} and the server has {now}");
        }

        private void Do(Step step)
        {
            switch (step)
            {
                case Step.Wait:
                    clock.Advance(TimeSpan.FromSeconds(1));
                    break;
                case Step.Connect when open:
                    firstConnect = false;
                    connection.Become(LiveConnectionState.Connected);
                    break;
                case Step.Cut when open:
                    firstConnect = false;
                    mayBeOld = true;
                    connection.Become(LiveConnectionState.Reconnecting);
                    break;
                // In the browser too, what changes between a page's own reading and its very first connection is left to the next signal.
                case Step.Change when !firstConnect:
                    now++;
                    mayBeOld |= !shown || line.State != LiveConnectionState.Connected;
                    if (line.State == LiveConnectionState.Connected)
                    {
                        connection.Send(new LiveSignal(LiveTopic.Stock, [], [], []));
                    }

                    break;
                case Step.ShowOrHide:
                    shown = !shown;
                    page.Show(open && shown);
                    break;
                case Step.LockOrOpen:
                    LockOrOpen();
                    break;
                case Step.Load:
                    page.Dispose();
                    Load();
                    break;
                case Step.LookAway when shown:
                    Do(Step.ShowOrHide);
                    Do(Step.Change);
                    Do(Step.ShowOrHide);
                    break;
            }
        }

        private void LockOrOpen()
        {
            open = !open;
            if (open)
            {
                _ = line.StartAsync();
                page.Show(shown);
            }
            else
            {
                page.Show(false);
                _ = line.StopAsync();
                (firstConnect, mayBeOld) = (false, true);
            }
        }

        private void Load()
        {
            page = new TabLiveTransport(line, clock);
            page.Show(open && shown);
            // It reads as it is built, and in a locked workspace in vain.
            read = open ? now : -1;
            mayBeOld = IsAway;
            firstConnect = line.State == LiveConnectionState.Connecting;
            var live = new LiveUpdates(page, clock);
            _ = live.StartAsync("ayse");
            live.Subscribe([LiveTopic.Stock], signal =>
            {
                Hear(signal.Wide);
                return Task.CompletedTask;
            });
        }

        private void Hear(bool readsEverything)
        {
            if (!open || !shown)
            {
                problem ??= "it hears something while nobody sees it";
            }

            if (readsEverything)
            {
                problem ??= mayBeOld ? null : "it reads and has missed nothing";
                // Also while the connection is being made: until it is there, more may pass the page by.
                mayBeOld = line.State != LiveConnectionState.Connected;
            }

            read = now;
        }
    }

    /// <summary>A thread of the window where everything comes at once: the order is the test's.</summary>
    private sealed class SameThread : IUiThread
    {
        public bool IsCurrent => true;

        public void Post(Action action) => action();
    }
}

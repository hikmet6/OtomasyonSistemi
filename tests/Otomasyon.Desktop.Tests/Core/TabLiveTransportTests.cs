using Otomasyon.Desktop.Core.Live;
using Otomasyon.IntegrationTests;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Live;

namespace Otomasyon.Desktop.Tests.Core;

/// <summary>What the screens of a tab hear, through the <see cref="LiveUpdates"/> they really use.</summary>
public sealed class TabLiveTransportTests : IDisposable
{
    private static readonly LiveSignal Signal = new(LiveTopic.Stock, [Guid.NewGuid()], [], [], null, Wide: false);

    private readonly UiPump ui = new();
    private readonly ManualTimeProvider clock = new();
    private readonly List<FakeLine> lines = [];
    private readonly WorkspaceLive workspace;

    public TabLiveTransportTests() => workspace = new WorkspaceLive(
        () =>
        {
            lines.Add(new FakeLine());
            return lines[^1];
        },
        ui);

    public void Dispose() => ui.Dispose();

    [Fact]
    public Task A_shown_tab_hears_what_a_browser_hears() => ui.RunAsync(async () =>
    {
        await workspace.StartAsync();
        var tab = await OpenAsync(shown: true);
        await BecomeAsync(LiveConnectionState.Connected);
        await SendAsync();
        await BecomeAsync(LiveConnectionState.Reconnecting);
        Assert.Equal(0, tab.Reads);

        await BecomeAsync(LiveConnectionState.Connected);

        Assert.Equal((1, 1), (tab.Signals, tab.Reads));
        Assert.Equal(
            [LiveConnectionState.Connecting, LiveConnectionState.Connected, LiveConnectionState.Reconnecting, LiveConnectionState.Connected], tab.States);
    });

    [Fact]
    public Task Started_a_second_time_the_workspace_keeps_the_connection_it_has() => ui.RunAsync(async () =>
    {
        var tab = await ConnectedAsync();

        await workspace.StartAsync();
        await SendAsync();

        Assert.Single(lines);
        Assert.Equal((LiveConnectionState.Connected, 1), (tab.Transport.State, tab.Signals));
    });

    [Fact]
    public Task A_signal_that_came_while_it_was_hidden_is_read_once_when_it_is_shown() => ui.RunAsync(async () =>
    {
        var tab = await ConnectedAsync();
        tab.Transport.Show(false);
        await SendAsync();
        await SendAsync();
        Assert.Equal((0, 0), (tab.Signals, tab.Reads));

        tab.Transport.Show(true);
        clock.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal((0, 1), (tab.Signals, tab.Reads));
    });

    [Fact]
    public Task A_cut_that_was_over_before_it_is_shown_is_read_once_and_changes_no_state() => ui.RunAsync(async () =>
    {
        var tab = await ConnectedAsync();
        tab.States.Clear();
        tab.Transport.Show(false);
        await BecomeAsync(LiveConnectionState.Reconnecting);
        await BecomeAsync(LiveConnectionState.Connected);
        Assert.Equal(0, tab.Reads);

        tab.Transport.Show(true);
        clock.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal(1, tab.Reads);
        Assert.Empty(tab.States);
    });

    [Fact]
    public Task A_signal_and_a_cut_together_are_read_once() => ui.RunAsync(async () =>
    {
        var tab = await ConnectedAsync();
        tab.Transport.Show(false);
        await SendAsync();
        await BecomeAsync(LiveConnectionState.Reconnecting);
        await BecomeAsync(LiveConnectionState.Connected);
        await SendAsync();

        tab.Transport.Show(true);
        clock.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal((0, 1), (tab.Signals, tab.Reads));
    });

    [Fact]
    public Task A_tab_that_missed_nothing_reads_nothing_however_often_it_is_shown() => ui.RunAsync(async () =>
    {
        var tab = await ConnectedAsync();
        tab.States.Clear();

        for (var time = 0; time < 5; time++)
        {
            tab.Transport.Show(false);
            clock.Advance(TimeSpan.FromMinutes(1));
            tab.Transport.Show(true);
        }

        Assert.Equal(0, tab.Reads);
        Assert.Empty(tab.States);
    });

    [Fact]
    public Task Shown_during_a_cut_it_says_so_reads_at_once_and_again_when_the_connection_is_back() => ui.RunAsync(async () =>
    {
        var tab = await ConnectedAsync();
        tab.States.Clear();
        tab.Transport.Show(false);
        await BecomeAsync(LiveConnectionState.Reconnecting);

        tab.Transport.Show(true);
        Assert.Equal([LiveConnectionState.Reconnecting], tab.States);
        Assert.Equal(1, tab.Reads);

        await BecomeAsync(LiveConnectionState.Connected);
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(2, tab.Reads);
    });

    [Fact]
    public Task Hidden_during_a_cut_and_shown_in_it_again_it_reads_like_one_that_was_hidden_before() => ui.RunAsync(async () =>
    {
        var tab = await ConnectedAsync();
        await BecomeAsync(LiveConnectionState.Reconnecting);
        tab.Transport.Show(false);

        tab.Transport.Show(true);
        Assert.Equal(1, tab.Reads);

        await BecomeAsync(LiveConnectionState.Connected);
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(2, tab.Reads);
    });

    [Fact]
    public Task Hidden_during_a_cut_and_shown_after_it_it_reads_once_and_not_twice() => ui.RunAsync(async () =>
    {
        var tab = await ConnectedAsync();
        await BecomeAsync(LiveConnectionState.Reconnecting);
        tab.Transport.Show(false);
        await SendAsync();
        await BecomeAsync(LiveConnectionState.Connected);

        tab.Transport.Show(true);
        clock.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal(LiveConnectionState.Connected, tab.Transport.State);
        Assert.Equal(1, tab.Reads);
    });

    [Fact]
    public Task What_was_missed_right_after_a_read_is_read_when_the_screens_take_it_again() => ui.RunAsync(async () =>
    {
        var tab = await ConnectedAsync();
        await MissAsync(tab);
        tab.Transport.Show(true);
        Assert.Equal(1, tab.Reads);

        clock.Advance(TimeSpan.FromSeconds(0.5));
        await MissAsync(tab);
        clock.Advance(TimeSpan.FromSeconds(0.5));
        tab.Transport.Show(true);
        clock.Advance(TimeSpan.FromSeconds(0.999));
        Assert.Equal(1, tab.Reads);

        clock.Advance(TimeSpan.FromSeconds(0.001));
        Assert.Equal(2, tab.Reads);
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(2, tab.Reads);
    });

    [Fact]
    public Task Hidden_again_before_that_it_keeps_it_for_the_next_time() => ui.RunAsync(async () =>
    {
        var tab = await ConnectedAsync();
        await MissAsync(tab);
        tab.Transport.Show(true);
        await MissAsync(tab);
        tab.Transport.Show(true);
        tab.Transport.Show(false);
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(1, tab.Reads);

        tab.Transport.Show(true);

        Assert.Equal(2, tab.Reads);
    });

    [Fact]
    public Task A_read_after_a_cut_counts_too_when_the_screens_drop_the_next_one() => ui.RunAsync(async () =>
    {
        var tab = await ConnectedAsync();
        await BecomeAsync(LiveConnectionState.Reconnecting);
        await BecomeAsync(LiveConnectionState.Connected);
        Assert.Equal(1, tab.Reads);

        clock.Advance(TimeSpan.FromSeconds(1));
        await MissAsync(tab);
        tab.Transport.Show(true);
        Assert.Equal(1, tab.Reads);
        clock.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(2, tab.Reads);
    });

    [Fact]
    public Task Locked_and_opened_again_every_tab_reads_once_and_nothing_of_the_old_connection_arrives() => ui.RunAsync(async () =>
    {
        var (front, behind) = (await ConnectedAsync(), await OpenAsync(shown: false));
        behind.Transport.Show(true);
        behind.Transport.Show(false);
        front.States.Clear();

        front.Transport.Show(false);
        await workspace.StopAsync();
        Assert.True(lines[0].Stopped);
        Assert.Empty(front.States);

        await workspace.StartAsync();
        front.Transport.Show(true);
        lines[0].Send(Signal);
        lines[0].Become(LiveConnectionState.Reconnecting);
        await ui.IdleAsync();
        Assert.Equal((0, 0), (front.Signals, front.Reads));

        await BecomeAsync(LiveConnectionState.Connected);
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal([LiveConnectionState.Connecting, LiveConnectionState.Connected], front.States);
        Assert.Equal(1, front.Reads);

        Assert.Equal(0, behind.Reads);
        behind.Transport.Show(true);
        Assert.Equal(1, behind.Reads);
        Assert.Equal(2, lines.Count);
    });

    [Fact]
    public Task What_a_connection_had_on_its_way_when_it_was_stopped_is_dropped() => ui.RunAsync(async () =>
    {
        var tab = await ConnectedAsync();
        tab.States.Clear();

        lines[0].Send(Signal);
        lines[0].Become(LiveConnectionState.Reconnecting);
        await workspace.StopAsync();
        await ui.IdleAsync();

        Assert.Equal(0, tab.Signals);
        Assert.Equal([LiveConnectionState.Disconnected], tab.States);
    });

    [Fact]
    public Task Opened_again_without_a_connection_it_does_not_wait_for_one_to_read() => ui.RunAsync(async () =>
    {
        var tab = await ConnectedAsync();
        tab.Transport.Show(false);
        await workspace.StopAsync();
        await workspace.StartAsync();
        tab.Transport.Show(true);

        await BecomeAsync(LiveConnectionState.Reconnecting);

        Assert.Equal(1, tab.Reads);
    });

    /// <summary>A server, or what stands before it, can take the connection and then say nothing for minutes.</summary>
    [Fact]
    public Task Opened_again_before_a_server_that_stays_silent_it_waits_two_seconds_to_read_and_reads_again_when_it_is_connected() => ui.RunAsync(async () =>
    {
        var tab = await ConnectedAsync();
        tab.Transport.Show(false);
        await workspace.StopAsync();
        await workspace.StartAsync();
        tab.Transport.Show(true);
        clock.Advance(TimeSpan.FromSeconds(1.999));
        Assert.Equal(0, tab.Reads);

        clock.Advance(TimeSpan.FromSeconds(0.001));
        Assert.Equal(1, tab.Reads);
        clock.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal(1, tab.Reads);

        await BecomeAsync(LiveConnectionState.Connected);
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(2, tab.Reads);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task A_page_that_was_built_while_the_workspace_was_locked_reads_again_when_it_is_open(bool first) => ui.RunAsync(async () =>
    {
        var tab = await OpenAsync(shown: false);
        await workspace.StartAsync();
        if (first)
        {
            tab.Transport.Show(true);
        }

        await BecomeAsync(LiveConnectionState.Connected);
        tab.Transport.Show(true);
        clock.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal(1, tab.Reads);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task A_page_that_was_built_during_a_cut_reads_again_once_when_the_connection_is_back(bool shown) => ui.RunAsync(async () =>
    {
        await ConnectedAsync();
        await BecomeAsync(LiveConnectionState.Reconnecting);
        var tab = await OpenAsync(shown);
        Assert.Equal(0, tab.Reads);

        // What changed between its first reading and now came over no connection.
        await BecomeAsync(LiveConnectionState.Connected);
        tab.Transport.Show(true);
        clock.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal(1, tab.Reads);
    });

    [Fact]
    public Task A_page_that_was_built_behind_reads_again_only_for_what_came_after_it() => ui.RunAsync(async () =>
    {
        await ConnectedAsync();
        var (quiet, late) = (await OpenAsync(shown: false), await OpenAsync(shown: false));
        quiet.Transport.Show(true);
        quiet.Transport.Show(false);
        await SendAsync();
        late.Transport.Show(true);

        Assert.Equal((0, 1), (quiet.Reads, late.Reads));
    });

    [Fact]
    public Task The_events_of_other_threads_arrive_on_the_ui_thread_in_their_order() => ui.RunAsync(async () =>
    {
        var tab = await ConnectedAsync();
        tab.States.Clear();
        var threads = new List<bool>();
        tab.Transport.Received += _ => threads.Add(ui.IsCurrent);
        tab.Transport.StateChanged += () => threads.Add(ui.IsCurrent);

        await Task.Run(() =>
        {
            lines[0].Send(Signal);
            lines[0].Become(LiveConnectionState.Reconnecting);
            lines[0].Become(LiveConnectionState.Connected);
            lines[0].Become(LiveConnectionState.Reconnecting);
        }, TestContext.Current.CancellationToken);
        await ui.IdleAsync();

        Assert.Equal([true, true, true, true], threads);
        Assert.Equal([LiveConnectionState.Reconnecting, LiveConnectionState.Connected, LiveConnectionState.Reconnecting], tab.States);
    });

    [Fact]
    public Task A_tab_that_has_stopped_or_is_gone_hears_nothing_and_the_others_go_on() => ui.RunAsync(async () =>
    {
        var (stopped, gone, other) = (await ConnectedAsync(), await OpenAsync(shown: true), await OpenAsync(shown: true));
        stopped.Live.Stop();
        await MissAsync(gone);
        gone.Transport.Show(true);
        await MissAsync(gone);
        gone.Transport.Show(true);
        Assert.Equal(3, clock.Timers);
        gone.Transport.Dispose();
        Assert.Equal(2, clock.Timers);
        other.Signals = 0;
        Assert.Equal(1, gone.Reads);

        await SendAsync();
        clock.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal((0, 0), (stopped.Signals, stopped.Reads));
        Assert.Equal((0, 1), (gone.Signals, gone.Reads));
        Assert.Equal(1, other.Signals);
        Assert.Equal(LiveConnectionState.Disconnected, stopped.Transport.State);
        Assert.Single(lines);
    });

    private async Task<Tab> ConnectedAsync()
    {
        await workspace.StartAsync();
        var tab = await OpenAsync(shown: true);
        await BecomeAsync(LiveConnectionState.Connected);
        Assert.Equal((0, 0), (tab.Signals, tab.Reads));
        return tab;
    }

    private async Task<Tab> OpenAsync(bool shown)
    {
        var tab = new Tab(new TabLiveTransport(workspace, clock), clock);
        tab.Transport.Show(shown);
        await tab.Live.StartAsync("ayse");
        return tab;
    }

    private async Task MissAsync(Tab tab)
    {
        tab.Transport.Show(false);
        await SendAsync();
    }

    private async Task SendAsync()
    {
        lines[^1].Send(Signal);
        await ui.IdleAsync();
    }

    private async Task BecomeAsync(LiveConnectionState state)
    {
        lines[^1].Become(state);
        await ui.IdleAsync();
    }

    private sealed class Tab
    {
        public Tab(TabLiveTransport transport, TimeProvider clock)
        {
            Transport = transport;
            Live = new LiveUpdates(transport, clock);
            Live.StateChanged += () => States.Add(Live.State);
            Live.Subscribe([LiveTopic.Stock], signal =>
            {
                if (signal.Wide)
                {
                    Reads++;
                }
                else
                {
                    Signals++;
                }

                return Task.CompletedTask;
            });
        }

        public TabLiveTransport Transport { get; }

        public LiveUpdates Live { get; }

        public List<LiveConnectionState> States { get; } = [];

        public int Signals { get; set; }

        /// <summary>How often the screens were told to read everything again.</summary>
        public int Reads { get; private set; }
    }
}

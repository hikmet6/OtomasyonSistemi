using Otomasyon.Api.Live;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The server's merging and pacing of live signals (issue 17, K8): pure, on a clock the test holds. A topic's signals wait
/// a short window and merge; a topic sends at most once a second, once every ten seconds while everything waiting is bulk;
/// nothing is dropped (ids merge or the signal turns wide).
/// </summary>
public sealed class LiveCoalescerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 17, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid Depo = Guid.NewGuid();
    private static readonly Guid Magaza = Guid.NewGuid();

    private static LiveCoalescer Coalescer() => new(new LiveOptions());

    private static DateTimeOffset At(double seconds) => T0.AddSeconds(seconds);

    private static LiveSignal Stock(params Guid[] products) => new(LiveTopic.Stock, products, [], [Depo]);

    [Fact]
    public void The_defaults_are_the_agreed_ones()
    {
        var options = new LiveOptions();

        Assert.Equal(250, options.CoalesceMs);
        Assert.Equal(1000, options.MinIntervalMs);
        Assert.Equal(10000, options.BulkMinIntervalMs);
        Assert.Equal(10, options.AccessCacheSeconds);
        Assert.Equal(30, options.SweepSeconds);
        Assert.Equal(12, options.MaxConnectionHours);
        Assert.Equal("Live", LiveOptions.Section);
    }

    /// <summary>What one person read is told to that person alone (T2-13): it waits and is paced apart from the others' and from what everybody gets.</summary>
    [Fact]
    public void Personal_signals_of_two_users_do_not_merge()
    {
        var coalescer = Coalescer();
        Guid ayse = Guid.NewGuid(), mehmet = Guid.NewGuid();
        var everybody = new LiveSignal(LiveTopic.Notifications, [], [], [Depo]);
        LiveSignal Personal(Guid user) => new(LiveTopic.Notifications, [], [], []) { OnlyUserId = user };

        coalescer.Add(Personal(ayse), LivePace.Normal, At(0));
        coalescer.Add(everybody, LivePace.Normal, At(0));
        coalescer.Add(Personal(mehmet), LivePace.Normal, At(0));
        coalescer.Add(Personal(ayse), LivePace.Normal, At(0.1));
        var sent = coalescer.Drain(At(0.25));

        Assert.Equal(new Guid?[] { null, ayse, mehmet }.Order(), sent.Select(s => s.OnlyUserId).Order());
        Assert.Equal([Depo], sent.Single(s => s.OnlyUserId is null).BranchIds);
        Assert.All(sent, s => Assert.Equal((LiveTopic.Notifications, false), (s.Topic, s.Wide)));

        // One person's pace does not hold up another's.
        coalescer.Add(Personal(ayse), LivePace.Normal, At(0.3));
        Assert.Equal(At(1.25), coalescer.NextDue);
        coalescer.Drain(At(2));
        coalescer.Add(Personal(mehmet), LivePace.Normal, At(2));
        Assert.Equal(At(2.25), coalescer.NextDue);
    }

    [Fact]
    public void Two_signals_of_a_topic_in_the_window_go_as_one_with_their_ids_merged()
    {
        var coalescer = Coalescer();
        Guid a = Guid.NewGuid(), b = Guid.NewGuid(), binA = Guid.NewGuid(), binB = Guid.NewGuid();

        coalescer.Add(new LiveSignal(LiveTopic.Stock, [a], [binA], [Depo]), LivePace.Normal, At(0));
        coalescer.Add(new LiveSignal(LiveTopic.Stock, [b, a], [binB], [Magaza]), LivePace.Normal, At(0.1));

        Assert.Empty(coalescer.Drain(At(0.2)));
        Assert.Equal(At(0.25), coalescer.NextDue);
        var sent = Assert.Single(coalescer.Drain(At(0.25)));
        Assert.Equal(LiveTopic.Stock, sent.Topic);
        Assert.Equal(new[] { a, b }.Order(), sent.ProductIds.Order());
        Assert.Equal(new[] { binA, binB }.Order(), sent.BinIds.Order());
        Assert.Equal(new[] { Depo, Magaza }.Order(), sent.BranchIds.Order());
        Assert.False(sent.Wide);
    }

    [Fact]
    public void More_than_fifty_merged_ids_make_it_wide_with_empty_lists_and_the_locations_kept()
    {
        var coalescer = Coalescer();
        for (var i = 0; i < 30; i++)
        {
            coalescer.Add(Stock(Guid.NewGuid(), Guid.NewGuid()), LivePace.Normal, At(0));
        }

        var sent = Assert.Single(coalescer.Drain(At(1)));
        Assert.True(sent.Wide);
        Assert.Empty(sent.ProductIds);
        Assert.Empty(sent.BinIds);
        Assert.Equal([Depo], sent.BranchIds);
    }

    [Fact]
    public void A_signal_without_locations_widens_the_merged_one_to_every_location()
    {
        var coalescer = Coalescer();

        coalescer.Add(Stock(Guid.NewGuid()), LivePace.Normal, At(0));
        coalescer.Add(new LiveSignal(LiveTopic.Stock, [], [], [], null, Wide: true), LivePace.Normal, At(0.1));

        var sent = Assert.Single(coalescer.Drain(At(1)));
        Assert.True(sent.Wide);
        Assert.Empty(sent.BranchIds);
    }

    [Fact]
    public void The_document_stays_when_every_merged_signal_names_the_same_one()
    {
        var coalescer = Coalescer();
        Guid count = Guid.NewGuid(), other = Guid.NewGuid();

        coalescer.Add(new LiveSignal(LiveTopic.Counts, [], [], [], count), LivePace.Normal, At(0));
        coalescer.Add(new LiveSignal(LiveTopic.Counts, [], [], [], count), LivePace.Normal, At(0.1));
        var same = Assert.Single(coalescer.Drain(At(5)));
        coalescer.Add(new LiveSignal(LiveTopic.Counts, [], [], [], count), LivePace.Normal, At(10));
        coalescer.Add(new LiveSignal(LiveTopic.Counts, [], [], [], other), LivePace.Normal, At(10.1));
        var mixed = Assert.Single(coalescer.Drain(At(15)));

        Assert.Equal(count, same.DocumentId);
        Assert.Null(mixed.DocumentId);
    }

    [Fact]
    public void A_second_message_within_a_second_waits_and_merges()
    {
        var coalescer = Coalescer();
        Guid a = Guid.NewGuid(), b = Guid.NewGuid(), c = Guid.NewGuid();

        coalescer.Add(Stock(a), LivePace.Normal, At(0));
        Assert.Single(coalescer.Drain(At(0.25)));
        coalescer.Add(Stock(b), LivePace.Normal, At(0.3));
        coalescer.Add(Stock(c), LivePace.Normal, At(0.9));

        Assert.Empty(coalescer.Drain(At(0.6)));
        Assert.Empty(coalescer.Drain(At(1.2)));
        Assert.Equal(At(1.25), coalescer.NextDue);
        var second = Assert.Single(coalescer.Drain(At(1.25)));
        Assert.Equal(new[] { b, c }.Order(), second.ProductIds.Order());
    }

    [Fact]
    public void While_everything_waiting_is_bulk_a_topic_sends_every_ten_seconds()
    {
        var coalescer = Coalescer();

        coalescer.Add(Stock(Guid.NewGuid()), LivePace.Bulk, At(0));
        Assert.Single(coalescer.Drain(At(0.25)));
        coalescer.Add(Stock(Guid.NewGuid()), LivePace.Bulk, At(1));

        Assert.Empty(coalescer.Drain(At(5)));
        Assert.Equal(At(10.25), coalescer.NextDue);
        Assert.Single(coalescer.Drain(At(10.25)));
    }

    [Fact]
    public void A_normal_signal_joining_bulk_ones_brings_the_interval_back_to_a_second()
    {
        var coalescer = Coalescer();

        coalescer.Add(Stock(Guid.NewGuid()), LivePace.Bulk, At(0));
        Assert.Single(coalescer.Drain(At(0.25)));
        coalescer.Add(Stock(Guid.NewGuid()), LivePace.Bulk, At(1));
        coalescer.Add(new LiveSignal(LiveTopic.Stock, [], [], [Depo], null, Wide: true), LivePace.Normal, At(2));

        // Due a second after the last send, which has passed: the import's end goes at once.
        Assert.Equal(At(1.25), coalescer.NextDue);
        var last = Assert.Single(coalescer.Drain(At(2)));
        Assert.True(last.Wide);
    }

    [Fact]
    public void Topics_do_not_wait_for_each_other()
    {
        var coalescer = Coalescer();

        coalescer.Add(Stock(Guid.NewGuid()), LivePace.Normal, At(0));
        Assert.Single(coalescer.Drain(At(0.25)));
        coalescer.Add(new LiveSignal(LiveTopic.Counts, [], [], [], Guid.NewGuid()), LivePace.Normal, At(0.3));
        coalescer.Add(Stock(Guid.NewGuid()), LivePace.Normal, At(0.3));

        var counts = Assert.Single(coalescer.Drain(At(0.55)));
        Assert.Equal(LiveTopic.Counts, counts.Topic);
        Assert.Equal(LiveTopic.Stock, Assert.Single(coalescer.Drain(At(1.25))).Topic);
    }

    [Fact]
    public void Nothing_waits_after_a_drain()
    {
        var coalescer = Coalescer();
        Assert.Null(coalescer.NextDue);

        coalescer.Add(Stock(Guid.NewGuid()), LivePace.Normal, At(0));
        coalescer.Add(new LiveSignal(LiveTopic.Catalog, [], [], [], null, Wide: true), LivePace.Normal, At(0));
        Assert.Equal(2, coalescer.Drain(At(1)).Count);

        Assert.Null(coalescer.NextDue);
        Assert.Empty(coalescer.Drain(At(100)));
    }

    [Fact]
    public void A_long_opening_import_sends_few_messages_and_loses_no_card()
    {
        var coalescer = Coalescer();
        var inputs = new List<(DateTimeOffset At, LiveSignal Signal, LivePace Pace)>();
        var products = new List<Guid>();
        for (var part = 0; part < 120; part++)
        {
            var ids = part % 10 == 0
                ? Enumerable.Range(0, 60).Select(_ => Guid.NewGuid()).ToList()
                : [Guid.NewGuid(), Guid.NewGuid()];
            products.AddRange(ids);
            inputs.Add((At(part * 1.25), new LiveSignal(LiveTopic.Stock, ids, [], [Depo]), LivePace.Bulk));
        }

        var sent = Run(coalescer, inputs);

        Assert.InRange(sent.Count, 1, 16);
        Assert.Contains(sent, s => !s.Signal.Wide);
        AssertNoneLost(inputs, sent);
        Assert.Null(coalescer.NextDue);
    }

    [Fact]
    public void Every_id_that_goes_in_comes_out_named_or_wide()
    {
        var random = new Random(17);
        var coalescer = Coalescer();
        var inputs = new List<(DateTimeOffset At, LiveSignal Signal, LivePace Pace)>();
        var time = 0.0;
        for (var i = 0; i < 200; i++)
        {
            time += random.NextDouble();
            var topic = (LiveTopic)random.Next(1, 6);
            var ids = Enumerable.Range(0, random.Next(0, 8)).Select(_ => Guid.NewGuid()).ToList();
            inputs.Add((At(time), new LiveSignal(topic, ids, [], []), random.Next(3) == 0 ? LivePace.Bulk : LivePace.Normal));
        }

        var sent = Run(coalescer, inputs);

        AssertNoneLost(inputs, sent);
    }

    [Fact]
    public void A_changed_pace_applies_without_a_restart()
    {
        var options = new LiveOptions();
        var coalescer = new LiveCoalescer(() => options);
        coalescer.Add(Stock(Guid.NewGuid()), LivePace.Normal, At(0));
        Assert.Single(coalescer.Drain(At(0.25)));

        options = new LiveOptions { MinIntervalMs = 5000 };
        coalescer.Add(Stock(Guid.NewGuid()), LivePace.Normal, At(0.5));

        Assert.Equal(At(5.25), coalescer.NextDue);
    }

    /// <summary>
    /// Every id that went in comes out in a signal of its topic sent at or after it went in, named or wide (review 17
    /// engine M-5): a wide signal sent before the id arrived does not count.
    /// </summary>
    private static void AssertNoneLost(
        List<(DateTimeOffset At, LiveSignal Signal, LivePace Pace)> inputs, List<(DateTimeOffset At, LiveSignal Signal)> sent)
    {
        foreach (var (at, signal, _) in inputs)
        {
            foreach (var id in signal.ProductIds)
            {
                Assert.True(
                    sent.Any(s => s.At >= at && s.Signal.Topic == signal.Topic && (s.Signal.Wide || s.Signal.ProductIds.Contains(id))),
                    $"Product {id} of {signal.Topic} at {at:HH:mm:ss.fff} was dropped.");
            }
        }
    }

    /// <summary>Feeds the signals at their times and drains whenever something is due, as the broadcaster's loop does.</summary>
    private static List<(DateTimeOffset At, LiveSignal Signal)> Run(LiveCoalescer coalescer, List<(DateTimeOffset At, LiveSignal Signal, LivePace Pace)> inputs)
    {
        var sent = new List<(DateTimeOffset At, LiveSignal Signal)>();
        var next = 0;
        while (next < inputs.Count || coalescer.NextDue is not null)
        {
            var due = coalescer.NextDue;
            if (next < inputs.Count && (due is null || inputs[next].At <= due))
            {
                var (at, signal, pace) = inputs[next++];
                coalescer.Add(signal, pace, at);
                sent.AddRange(coalescer.Drain(at).Select(s => (at, s)));
            }
            else
            {
                sent.AddRange(coalescer.Drain(due!.Value).Select(s => (due.Value, s)));
            }
        }

        return sent;
    }
}

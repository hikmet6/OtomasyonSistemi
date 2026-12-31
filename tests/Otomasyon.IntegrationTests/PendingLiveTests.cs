using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Jobs.Contracts;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Equivalence;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Jobs;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Notifications;
using Otomasyon.Web.Ui.Pending;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Bekleyen İşler on live signals (issue 17, K11): a shower of reservation, count, device, catalog, receiving, putaway,
/// stock, transfer and notification signals becomes one read (stock since T2-02: Raflanacak counts Gelenler), nothing is read after sign-out, a
/// reconnect reads once, and a source the user may not see is still never asked. Pure, with fake clients and a hand-moved
/// clock.
/// </summary>
public sealed class PendingLiveTests
{
    private static readonly string[] Everything =
    [
        InventoryPermissions.ReservationsView, InventoryPermissions.CountsView, InventoryPermissions.BinsView, InventoryPermissions.StockView, InventoryPermissions.CountsApprove,
        IdentityPermissions.DevicesView, CatalogPermissions.EquivalenceView, InventoryPermissions.ReceivingView, InventoryPermissions.ReceivingPerform,
        PutawayPermissions.View, PutawayPermissions.Perform, TransferPermissions.View, TransferPermissions.Receive, JobsPermissions.Manage,
    ];

    private readonly ManualTimeProvider clock = new();
    private readonly FakeLiveTransport transport = new();
    private readonly List<string> endpoints = [];
    private readonly LiveUpdates live;
    private readonly PendingWork pending;
    private readonly NotificationDesk desk = new() { Items = [NotificationDesk.Item(1)] };
    private readonly NotificationFeed feed;
    private readonly PendingLive pendingLive;

    public PendingLiveTests()
    {
        live = new LiveUpdates(transport, clock);
        pending = new PendingWork(
            Fake.Of<IOrdersClient>((_, _) => Answer("reservations", ApiResult<OrderSummary>.Success(new(1, 1)))),
            Fake.Of<ICountsClient>((_, _) => Answer("counts", ApiResult<CountSummary>.Success(new(1, 1, 0)))),
            Fake.Of<IIdentityAdminClient>((_, _) => Answer("devices", ApiResult<IReadOnlyList<RegisteredDeviceSummary>>.Success([]))),
            Fake.Of<IEquivalenceClient>((_, _) => Answer("affixes", ApiResult<IReadOnlyList<UndefinedAffix>>.Success([]))),
            Fake.Of<IReceiptsClient>((_, _) => Answer("receipts", ApiResult<ReceiptSummary>.Success(new(1, 1)))),
            Fake.Of<IPutawayClient>((_, _) => Answer("putaway", ApiResult<PutawaySummary>.Success(new(1)))),
            Fake.Of<ITransfersClient>((_, _) => Answer("transfers", ApiResult<TransferSummary>.Success(new(1, 1, 1, 1)))),
            Fake.Of<IPutBackClient>((_, _) => throw new InvalidOperationException("Not asked without the right to put back.")),
            Fake.Of<IJobsClient>((_, _) => Answer("jobs", ApiResult<IReadOnlyList<JobSummary>>.Success([]))));
        feed = new NotificationFeed(desk);
        pendingLive = new PendingLive(live, pending, feed, clock);
    }

    private async Task UsedAsync(Func<string, bool> permissions)
    {
        await live.StartAsync("ayse");
        await pending.UseAsync(permissions, null);
        await feed.UseAsync();
        pendingLive.Attach();
        endpoints.Clear();
        desk.Calls.Clear();
    }

    [Fact]
    public async Task A_shower_of_work_signals_becomes_one_read()
    {
        await UsedAsync(Everything.Contains);

        foreach (var topic in PendingLive.Topics)
        {
            transport.Send(new LiveSignal(topic, [], [], [], Guid.NewGuid()));
            transport.Send(LiveSignal.Everything(topic));
        }

        clock.Advance(TimeSpan.FromSeconds(1));
        await pending.Idle();

        Assert.Equal(["affixes", "counts", "devices", "jobs", "putaway", "receipts", "reservations", "transfers"], endpoints.Order());
        clock.Advance(TimeSpan.FromSeconds(5));
        await pending.Idle();
        Assert.Equal(8, endpoints.Count);
    }

    [Fact]
    public async Task A_stock_signal_reads_once_since_raflanacak_counts_stock()
    {
        await UsedAsync(Everything.Contains);

        transport.Send(LiveSignal.Everything(LiveTopic.Stock));
        clock.Advance(TimeSpan.FromSeconds(3));
        await pending.Idle();

        Assert.Equal(["affixes", "counts", "devices", "jobs", "putaway", "receipts", "reservations", "transfers"], endpoints.Order());
    }

    /// <summary>T2-06: a transfer opened, sent or taken over by somebody else changes the rows without a stock signal of its own.</summary>
    [Fact]
    public async Task A_transfer_signal_reads_once()
    {
        await UsedAsync(k => k is TransferPermissions.View or TransferPermissions.Receive);

        transport.Send(new LiveSignal(LiveTopic.Transfers, [], [], [Guid.NewGuid(), Guid.NewGuid()], Guid.NewGuid()));
        clock.Advance(TimeSpan.FromSeconds(1));
        await pending.Idle();

        Assert.Equal(["transfers"], endpoints);
    }

    /// <summary>T2-14: a job that failed, or ran well again, is on the bell without going to another screen.</summary>
    [Fact]
    public async Task A_jobs_signal_reads_the_jobs_once()
    {
        await UsedAsync(JobsPermissions.Manage.Equals);

        transport.Send(LiveSignal.Everything(LiveTopic.Jobs));
        clock.Advance(TimeSpan.FromSeconds(1));
        await pending.Idle();

        Assert.Equal(["jobs"], endpoints);
    }

    /// <summary>
    /// T2-13: a new notification, or one read on this or another device, reads the notifications once and none of the work: that has
    /// topics of its own, goods that arrive for an order those of orders.
    /// </summary>
    [Fact]
    public async Task A_notification_signal_reads_the_notifications_once_and_no_work()
    {
        await UsedAsync(InventoryPermissions.ReservationsView.Equals);
        desk.Items = [NotificationDesk.Item(2), .. desk.Items];

        transport.Send(LiveSignal.Everything(LiveTopic.Notifications));
        transport.Send(LiveSignal.Everything(LiveTopic.Notifications));
        clock.Advance(TimeSpan.FromSeconds(1));
        await Task.WhenAll(pending.Idle(), feed.Idle());

        Assert.Empty(endpoints);
        Assert.Equal(["summary", "list"], desk.Calls);
        Assert.Equal(2, feed.Unread);
    }

    /// <summary>T2-13: work somebody finished makes its notification done, so the topics of that work read the notifications too, once.</summary>
    [Theory]
    [InlineData(LiveTopic.Reservations)]
    [InlineData(LiveTopic.Transfers)]
    [InlineData(LiveTopic.Receiving)]
    [InlineData(LiveTopic.Counts)]
    [InlineData(LiveTopic.Stock)]
    public async Task A_signal_of_work_that_is_told_of_reads_the_notifications_too(LiveTopic topic)
    {
        await UsedAsync(Everything.Contains);
        desk.Items = [NotificationDesk.Item(1, done: "Tamamlandı")];

        transport.Send(LiveSignal.Everything(topic));
        clock.Advance(TimeSpan.FromSeconds(1));
        await Task.WhenAll(pending.Idle(), feed.Idle());

        Assert.Equal(0, feed.Unread);
        Assert.Equal(["summary", "list"], desk.Calls);
        Assert.Equal(8, endpoints.Count);
    }

    [Fact]
    public async Task Nothing_is_read_after_sign_out()
    {
        await UsedAsync(Everything.Contains);

        transport.Send(LiveSignal.Everything(LiveTopic.Counts));
        pendingLive.Detach();
        pending.Reset();
        feed.Reset();
        transport.Send(LiveSignal.Everything(LiveTopic.Counts));
        clock.Advance(TimeSpan.FromSeconds(3));
        await pending.Idle();

        Assert.Empty(endpoints);
        Assert.Empty(desk.Calls);
    }

    [Fact]
    public async Task A_reconnect_reads_once()
    {
        await UsedAsync(Everything.Contains);
        transport.Become(LiveConnectionState.Connected);
        transport.Become(LiveConnectionState.Reconnecting);

        transport.Become(LiveConnectionState.Connected);
        clock.Advance(TimeSpan.FromSeconds(1));
        await pending.Idle();

        Assert.Equal(8, endpoints.Count);
        Assert.Equal(["summary", "list"], desk.Calls);
    }

    [Fact]
    public async Task A_source_the_user_may_not_see_is_never_asked()
    {
        await UsedAsync(InventoryPermissions.ReservationsView.Equals);

        foreach (var topic in PendingLive.Topics)
        {
            transport.Send(LiveSignal.Everything(topic));
        }

        clock.Advance(TimeSpan.FromSeconds(1));
        await pending.Idle();

        Assert.Equal(["reservations"], endpoints);
    }

    [Fact]
    public void Attaching_twice_subscribes_once()
    {
        pendingLive.Attach();
        pendingLive.Attach();
        pendingLive.Detach();
        pendingLive.Detach();

        Assert.Equal(
            [LiveTopic.Reservations, LiveTopic.Counts, LiveTopic.Devices, LiveTopic.Catalog, LiveTopic.Receiving, LiveTopic.Putaway, LiveTopic.Stock,
                LiveTopic.Transfers, LiveTopic.Jobs],
            PendingLive.Topics);
    }

    private async Task<object> Answer(string endpoint, object result)
    {
        endpoints.Add(endpoint);
        await Task.Yield();
        return result;
    }
}

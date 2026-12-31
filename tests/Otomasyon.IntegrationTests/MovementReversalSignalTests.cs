using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Otomasyon.Api;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// What "Geri al" tells the open screens for each kind of document (issue 17, T2-02, T2-04, T2-06, T2-08): exactly these
/// signals, in this order, after the engine's own. Read where they are published: the hub merges signals sent close together.
/// </summary>
public sealed class MovementReversalSignalTests(ReversalApiFactory factory) : IClassFixture<ReversalApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_reservations_movement_tells_its_orders_and_pick_lists()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = (await world.BearingAsync()).Id;
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product, "A-01", 5);
        var id = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product, 2)))).Order.Header.Id;
        var delivery = (await world.Admin.ActedAsync(id, "deliver", new DeliverOrderRequest(StockOperationTestData.NewKey()))).Operation!.MovementId;

        Assert.Equal([Told(LiveTopic.Reservations, id), Told(LiveTopic.Picking, id)], await ToldByReversingAsync(world, delivery));
    }

    /// <summary>The order's other transfer was received already: only the one still being prepared is told.</summary>
    [Fact]
    public async Task An_orders_movement_tells_the_transfer_prepared_for_it_after_the_order()
    {
        var (order, route, _, delivery) = await (await TransferRoute.CreateAsync(factory)).DeliveredWithAnotherAsync(picked: true);
        var (id, transfer, source) = (order.Header.Id, route.Document.Id, route.Source.Branch.Id);

        Assert.Equal(
            [
                Told(LiveTopic.Reservations, id), Told(LiveTopic.Picking, id),
                Told(LiveTopic.Transfers, transfer, source, route.Target.Branch.Id), Told(LiveTopic.Picking, transfer, source),
            ],
            await ToldByReversingAsync(route.Target, delivery));
    }

    [Fact]
    public async Task A_transfers_picking_tells_both_ends_and_the_senders_pick_lists()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", 5);
        route = route.For(await route.OpenedAsync(new TransferProduct(product, 4)));
        var picked = await route.PickedAsync(product, 4);
        var (id, source) = (route.Document.Id, route.Source.Branch.Id);

        Assert.Equal(
            [Told(LiveTopic.Transfers, id, source, route.Target.Branch.Id), Told(LiveTopic.Picking, id, source)],
            await ToldByReversingAsync(route.Source, picked.MovementId));
    }

    [Fact]
    public async Task A_shelving_tells_its_putaway_list()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveIntoIncomingAsync(product, 2, world.Boxed);
        var list = await world.Admin.OpenedAsync(PutawayTestData.Open(world));
        var shelved = await world.Admin.ShelvedAsync(list.Header.Id, list.Lines[0].Id, world.Bin("AA01").Id, 2);

        Assert.Equal([Told(LiveTopic.Putaway, list.Header.Id)], await ToldByReversingAsync(world, shelved.Operation.MovementId));
    }

    [Fact]
    public async Task A_movement_without_a_document_to_repair_tells_nothing_more_than_the_engine()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.BearingAsync()).Id;
        var received = await route.Source.ReceiveAsync(product, "A-01", 5);
        Assert.Empty(await ToldByReversingAsync(route.Source, received.MovementId));

        // The engine takes a reference to a transfer that has no row; there are no ends to tell.
        var picked = await route.PickedAsync(product, 4, receive: true);
        Assert.Empty(await ToldByReversingAsync(route.Source, picked.MovementId));
    }

    [Fact]
    public async Task A_refused_reversal_tells_nobody()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var received = await world.ReceiveAsync((await world.BearingAsync()).Id, "A-01", 5);
        await world.ReverseByApiAsync(received.MovementId);
        var reason = await world.Admin.ReasonAsync(StockReasonScope.Reversal, "Yanlış girildi");
        var before = factory.Signals.Count;

        using var again = await SendAsync(world, received.MovementId, reason.Id);
        using var missing = await SendAsync(world, Guid.NewGuid(), reason.Id);
        using var noReason = await SendAsync(world, received.MovementId, null);

        Assert.Equal(
            (HttpStatusCode.BadRequest, HttpStatusCode.NotFound, HttpStatusCode.BadRequest), (again.StatusCode, missing.StatusCode, noReason.StatusCode));
        Assert.Equal(before, factory.Signals.Count);
    }

    /// <summary>Asked after the reason and before the ledger; the answer has no body, unlike the refusals.</summary>
    [Fact]
    public async Task Nobody_signed_in_is_answered_without_a_body_and_writes_nothing()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var received = await world.ReceiveAsync((await world.BearingAsync()).Id, "A-01", 5);
        var reason = await world.Admin.ReasonAsync(StockReasonScope.Reversal, "Yanlış girildi");
        var (movements, signals) = (await world.MovementCountAsync(), factory.Signals.Count);

        factory.Nobody = true;
        try
        {
            using var refused = await SendAsync(world, received.MovementId, reason.Id);
            using var noReason = await SendAsync(world, received.MovementId, null);

            Assert.Equal((HttpStatusCode.Unauthorized, string.Empty), (refused.StatusCode, await refused.Content.ReadAsStringAsync(Ct)));
            Assert.Null(refused.Content.Headers.ContentType);
            Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);
        }
        finally
        {
            factory.Nobody = false;
        }

        Assert.Equal((movements, signals), (await world.MovementCountAsync(), factory.Signals.Count));
    }

    private static Task<HttpResponseMessage> SendAsync(StockWorld world, Guid movementId, Guid? reasonId) =>
        world.Admin.PostAsJsonAsync($"/api/stock/movements/{movementId}/reverse", new ReverseMovementRequest(reasonId, null), Ct);

    /// <summary>A signal as the tests compare it; one of a repaired document names no product and no shelf.</summary>
    private static string Told(LiveTopic topic, Guid document, params Guid[] branches) => $"{topic} {document} [{string.Join(", ", branches)}] 0 0 False";

    /// <summary>What was told after the engine's own signals, which name the reversal or no document.</summary>
    private async Task<IReadOnlyList<string>> ToldByReversingAsync(StockWorld world, Guid movementId)
    {
        var before = factory.Signals.Count;
        var reversal = await world.ReverseByApiAsync(movementId);
        var told = factory.Signals.Skip(before).ToList();
        Assert.Equal((LiveTopic.Stock, (Guid?)reversal), (told[0].Topic, told[0].DocumentId));
        return [.. told.SkipWhile(s => s.DocumentId is null || s.DocumentId == reversal)
            .Select(s => $"{s.Topic} {s.DocumentId} [{string.Join(", ", s.BranchIds)}] {s.ProductIds.Count} {s.BinIds.Count} {s.Wide}")];
    }
}

/// <summary>The API with a live publisher that only keeps what it was told, and a session that can lose its user.</summary>
public sealed class ReversalApiFactory : OtomasyonApiFactory
{
    private readonly List<LiveSignal> signals = [];
    private readonly Lock gate = new();

    internal IReadOnlyList<LiveSignal> Signals
    {
        get
        {
            lock (gate)
            {
                return [.. signals];
            }
        }
    }

    /// <summary>The request passes the permission check, but names no user.</summary>
    internal bool Nobody { get; set; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            services.Replace(ServiceDescriptor.Singleton<ILiveSignals>(new Recorder(this)));
            services.Replace(ServiceDescriptor.Scoped<ICurrentUser>(provider =>
                new MaybeNobody(this, new HttpCurrentUser(provider.GetRequiredService<IHttpContextAccessor>()))));
        });
    }

    private sealed class Recorder(ReversalApiFactory owner) : ILiveSignals
    {
        public void Publish(LiveSignal signal, LivePace pace = LivePace.Normal)
        {
            lock (owner.gate)
            {
                owner.signals.Add(signal);
            }
        }
    }

    private sealed class MaybeNobody(ReversalApiFactory owner, HttpCurrentUser user) : ICurrentUser
    {
        public Guid? UserId => owner.Nobody ? null : user.UserId;
    }
}

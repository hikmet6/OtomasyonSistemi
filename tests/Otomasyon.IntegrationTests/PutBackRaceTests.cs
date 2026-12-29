using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// What an order holds and was given never passes what it wants, but for goods to be put back (T2-09, K3): the one way past
/// it was goods added to a reservation while it became an order.
/// </summary>
public sealed class PutBackRaceTests(PostingProbeApiFactory factory) : IClassFixture<PostingProbeApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Goods_added_to_a_reservation_that_became_an_order_meanwhile_do_not_raise_it(bool priced)
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "A-01", 10);
        var reservation = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 4)))).Order;
        var id = reservation.Header.Id;
        factory.Probe.Next(async _ => await world.Admin.ActedAsync(id, "convert", new ConvertOrderRequest(Key, reservation.Header.Version)));

        using var added = await world.Admin.PostAsJsonAsync(
            $"/api/orders/{id}/lines", new AddOrderLinesRequest(Key, [new OperationLine(product.Id, 3, UnitPrice: priced ? 12m : null)]), Ct);

        var body = await added.Content.ReadAsStringAsync(Ct);
        var state = (await world.Admin.ReservationAsync(id)).State(product.Id);
        Assert.True(added.StatusCode == HttpStatusCode.Conflict && state.Quantity == 4m, $"{(int)added.StatusCode} {state} {body}");
        Assert.Equal((4m, 0m), (state.Held, state.Delivered));
        Assert.Equal(6m, await world.QuantityAsync(product.Id, "A-01"));
        // The form reads the order again and says what happened, as for any change under it.
        Assert.Contains("\"version\"", body, StringComparison.Ordinal);
        await world.AssertOrderHoldsAsync(id, product.Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Goods_added_before_the_conversion_answer_their_key_as_they_were_written(bool priced)
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "A-01", 10);
        var id = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 4)))).Order.Header.Id;
        var form = new AddOrderLinesRequest(Key, [new OperationLine(product.Id, 1, UnitPrice: priced ? 12m : null)]);
        var added = await world.Admin.ActedAsync(id, "lines", form);
        await world.Admin.ActedAsync(id, "convert", new ConvertOrderRequest(Key, await world.VersionAsync(id)));

        var again = await world.Admin.ActedAsync(id, "lines", form);

        Assert.Equal((true, added.Operation!.MovementId), (again.Operation!.AlreadyPosted, again.Operation.MovementId));
        Assert.Equal((5m, 5m), (await world.Admin.ReservationAsync(id)).State(product.Id) is var state ? (state.Quantity, state.Held) : default);
    }

    /// <summary>The engine raises no order by itself any more: a posting that would need it is a fault of the program, and fails.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_posting_that_gives_an_order_more_than_it_wants_fails_loudly(bool wantsSome)
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var (product, other) = ((await world.BearingAsync()).Id, (await world.BearingAsync()).Id);
        await world.ReceiveAsync(product, "A-01", 10);
        var order = await world.WriteOrderAsync(wantsSome ? product : other, 4, 0);
        var document = new DocumentRef(DocumentKind.CustomerOrder, order);

        await Assert.ThrowsAsync<InvalidOperationException>(() => world.PostAsync(new PostingRequest(
            MovementKind.Reserve,
            [new PostingLine(product, 5, From: new StockSource(BinId: world.Bin("A-01").Id), To: new StockTarget(world.Area(BinKind.Reserved).Id, Document: document))],
            Document: document)));

        Assert.Equal((10m, 0m), (await world.QuantityAsync(product, "A-01"), await world.InAreaAsync(order, BinKind.Reserved)));
    }
}

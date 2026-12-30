using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// T2-04, K16 (owner answer S29): no price is entered at a delivery; the sale is written with the price of the document's
/// line, per base unit, whoever delivers, and a document without one is delivered all the same.
/// </summary>
public sealed class DeliveryPriceTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<(StockWorld World, ProductSummary Product, Guid CustomerId)> StockedAsync(bool boxed = false)
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync(
            units: boxed ? [new ProductUnit((await world.Admin.CreateUnitAsync(CatalogTestData.NewName("Kutu"))).Id, 12)] : null);
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 50);
        return (world, product, customer.Id);
    }

    private static async Task<Guid> ReservedAsync(StockWorld world, Guid customerId, OperationLine line) =>
        (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customerId, line))).Order.Header.Id;

    private static async Task<StockMovementLine> WrittenAsync(StockWorld world, Guid movementId) =>
        (await world.MovementAsync(movementId)).Lines.Single();

    [Fact]
    public async Task The_price_of_the_document_is_written_whoever_delivers_and_never_answered_to_who_may_not_see_it()
    {
        var (world, product, customerId) = await StockedAsync();
        var id = await ReservedAsync(world, customerId, new OperationLine(product.Id, 3, UnitPrice: 137.25m));
        using var deliverer = await world.OperatorAsync([InventoryPermissions.ReservationsDeliver, InventoryPermissions.ReservationsView]);

        using var response = await deliverer.OrderActionAsync(id, "deliver", new DeliverOrderRequest(StockOperationTestData.NewKey(), [new DeliverLine(product.Id, 1)]));
        var text = await response.Content.ReadAsStringAsync(Ct);
        var result = await StockOperationTestData.ReservationResultAsync(response);

        var line = await WrittenAsync(world, result.Operation!.MovementId);
        Assert.Equal(((decimal?)137.25m, "TRY", (Guid?)null), (line.UnitPrice, line.PriceCurrency, line.EnteredUnitId));
        Assert.DoesNotContain("137.25", text, StringComparison.Ordinal); // with its point: a time may well have a 137 in it
    }

    [Fact]
    public async Task A_price_per_box_is_written_per_base_unit_with_its_currency_and_rate()
    {
        var (world, product, customerId) = await StockedAsync(boxed: true);
        var box = Assert.Single(product.Units!).UnitId;
        var id = await ReservedAsync(world, customerId, new OperationLine(product.Id, 2, box, UnitPrice: 100, Currency: "EUR", Rate: 48.5m));

        var delivered = await world.Admin.ActedAsync(id, "deliver", new DeliverOrderRequest(StockOperationTestData.NewKey()));

        var line = await WrittenAsync(world, delivered.Operation!.MovementId);
        Assert.Equal((24m, (decimal?)8.33333333m, "EUR", (decimal?)48.5m), (line.Quantity, line.UnitPrice, line.PriceCurrency, line.PriceRate));
    }

    [Fact]
    public async Task A_document_without_a_price_is_delivered_without_one()
    {
        var (world, product, customerId) = await StockedAsync();
        var id = await ReservedAsync(world, customerId, new OperationLine(product.Id, 2));

        var delivered = await world.Admin.ActedAsync(id, "deliver", new DeliverOrderRequest(StockOperationTestData.NewKey()));

        Assert.Null((await WrittenAsync(world, delivered.Operation!.MovementId)).UnitPrice);
        Assert.NotNull(delivered.Operation.DeliveryNoteCode);
    }

    [Fact]
    public async Task A_price_an_old_open_tab_still_sends_is_ignored()
    {
        var (world, product, customerId) = await StockedAsync();
        var id = await ReservedAsync(world, customerId, new OperationLine(product.Id, 2, UnitPrice: 40));

        var delivered = await world.Admin.ActedAsync(id, "deliver", new
        {
            idempotencyKey = StockOperationTestData.NewKey(),
            lines = new[] { new { productId = product.Id, quantity = 1, unitPrice = 99, currency = "EUR", rate = 45 } },
        });

        var line = await WrittenAsync(world, delivered.Operation!.MovementId);
        Assert.Equal(((decimal?)40m, "TRY", (decimal?)null), (line.UnitPrice, line.PriceCurrency, line.PriceRate));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_same_delivery_sent_again_is_answered_from_its_movement_though_the_price_changed_meanwhile(bool wholeRest)
    {
        var (world, product, customerId) = await StockedAsync();
        var id = await ReservedAsync(world, customerId, new OperationLine(product.Id, 2, UnitPrice: 40));
        var form = new DeliverOrderRequest(StockOperationTestData.NewKey(), wholeRest ? null : [new DeliverLine(product.Id, 1)]);
        var first = await world.Admin.ActedAsync(id, "deliver", form);
        await world.InventoryAsync(db => db.OrderLines.Where(l => l.OrderId == id).ExecuteUpdateAsync(s => s.SetProperty(l => l.UnitPrice, 55m), Ct));

        var again = await world.Admin.ActedAsync(id, "deliver", form);

        Assert.Equal((first.Operation!.MovementId, true, first.Operation.DeliveryNoteCode),
            (again.Operation!.MovementId, again.Operation.AlreadyPosted, again.Operation.DeliveryNoteCode));
        Assert.Equal(40m, (await WrittenAsync(world, first.Operation.MovementId)).UnitPrice);
    }

    [Fact]
    public async Task A_delivery_written_with_its_own_price_before_this_version_is_answered_when_it_is_sent_again()
    {
        var (world, product, customerId) = await StockedAsync();
        var id = await ReservedAsync(world, customerId, new OperationLine(product.Id, 4, UnitPrice: 40));
        var (oneKey, twoKey) = (StockOperationTestData.NewKey(), StockOperationTestData.NewKey());
        var one = await OldDeliveryAsync(world, id, customerId, oneKey, new OperationLine(product.Id, 1, UnitPrice: 99, Currency: "EUR", Rate: 45));
        await OldDeliveryAsync(world, id, customerId, twoKey, new OperationLine(product.Id, 1, UnitPrice: 10), new OperationLine(product.Id, 1, UnitPrice: 12));
        var before = await world.MovementCountAsync();

        var again = await world.Admin.ActedAsync(id, "deliver", new DeliverOrderRequest(oneKey, [new DeliverLine(product.Id, 1)]));
        // Two prices for one product cannot be built again from the ledger: refused, and nothing is written twice.
        using var mixed = await world.Admin.OrderActionAsync(id, "deliver", new DeliverOrderRequest(twoKey, [new DeliverLine(product.Id, 1), new DeliverLine(product.Id, 1)]));

        Assert.Equal((one, true, (string?)null), (again.Operation!.MovementId, again.Operation.AlreadyPosted, again.Operation.DeliveryNoteCode));
        Assert.Equal(HttpStatusCode.Conflict, mixed.StatusCode);
        Assert.Equal(before, await world.MovementCountAsync());
        Assert.False(await world.InventoryAsync(db => db.DeliveryNotes.AnyAsync(n => n.OrderId == id, Ct)));
    }

    /// <summary>A delivery as it was written before T2-04: the price the deliverer sent, and no slip.</summary>
    private static Task<Guid> OldDeliveryAsync(StockWorld world, Guid orderId, Guid customerId, string key, params OperationLine[] lines) =>
        AsUser.RunAsync(world.Factory, world.AdminId, async services =>
        {
            var outcome = await services.GetRequiredService<IStockPosting>().PostAsync(
                new PostingRequest(
                    MovementKind.Deliver,
                    [.. lines.Select(l => new PostingLine(
                        l.ProductId, l.Quantity, From: new StockSource(world.Branch.Id, Document: new DocumentRef(DocumentKind.CustomerOrder, orderId)),
                        Price: new LinePrice(l.UnitPrice!.Value, l.Currency ?? "TRY", l.Rate)))],
                    key, PartyId: customerId, Document: new DocumentRef(DocumentKind.CustomerOrder, orderId)),
                world.Actor, Ct);
            Assert.Null(outcome.Failure);
            return outcome.Posted!.MovementId;
        });
}

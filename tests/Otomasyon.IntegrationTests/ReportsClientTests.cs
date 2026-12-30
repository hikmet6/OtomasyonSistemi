using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.Web.Ui.Reports;

namespace Otomasyon.IntegrationTests;

/// <summary>The web client's calls of the six reports of T2-11 and of Alım Önerisi (T2-12) against the real API, made by reflection as in <see cref="TransferClientTests"/>.</summary>
public sealed class ReportsClientTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_call_reaches_its_report_with_its_filters()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var type = Assembly.Load("Otomasyon.Web.Client").GetType("Otomasyon.Web.Client.HttpReportsClient", throwOnError: true)!;
        var client = (IReportsClient)Activator.CreateInstance(type, world.Admin)!;
        ProductSummary[] cards = [.. new[] { await world.BearingAsync(), await world.BearingAsync(), await world.BearingAsync(), await world.BearingAsync() }.OrderBy(p => p.InternalCode, StringComparer.Ordinal)];
        var today = OrderTestData.Today;
        await world.ReceiveAsync(cards[0].Id, "AA01", 10);
        await world.ReceiveAsync(cards[1].Id, "AA01", 10);
        await world.ReceiveAsync(cards[2].Id, "AA01", 10, today.AddDays(-200));
        await world.ReceiveAsync(cards[3].Id, "AA01", 10, today.AddDays(-20), world.Open, lot: "L-7");

        // The customer who comes first bought the card that comes last: the two orders of the pairs differ.
        var (first, last) = (await CustomerAsync("Ayşe"), await CustomerAsync("Veli"));
        await world.SellAsync(cards[1].Id, "AA01", 2, first);
        await world.SellAsync(cards[0].Id, "AA01", 3, last);
        var order = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, last, new OperationLine(cards[0].Id, 1)))).Order.Header.Id;
        await world.InventoryAsync(db => db.CustomerOrders.Where(o => o.Id == order).ExecuteUpdateAsync(set => set.SetProperty(o => o.ExpiresAt, today.AddDays(-5)), Ct));

        var here = new SaleReportQuery(world.Branch.Id, today, today);
        Assert.Equal([(first, cards[1].Id), (last, cards[0].Id)], await PairsAsync(byProduct: false, here));
        Assert.Equal([(last, cards[0].Id), (first, cards[1].Id)], await PairsAsync(byProduct: true, here));
        Assert.Equal([(first, cards[1].Id)], await PairsAsync(byProduct: true, here, skip: 1));
        Assert.Equal([(last, cards[0].Id)], await PairsAsync(byProduct: false, here with { PartyId = last }));
        Assert.Equal([(first, cards[1].Id)], await PairsAsync(byProduct: false, here with { ProductId = cards[1].Id }));

        var groups = (await client.GetSaleGroupsAsync(here with { Text = cards[1].InternalCode }, 0, 50, Ct)).Value!;
        Assert.Equal((cards[1].Id, 2m), (Assert.Single(Assert.Single(groups.Items).Members).ProductId, groups.Items[0].Quantity));
        var idle = (await client.GetIdleStockAsync(new(world.Branch.Id, Days: 100), 0, 50, Ct)).Value!;
        Assert.Equal((cards[2].Id, 200), (Assert.Single(idle.Items).ProductId, idle.Items[0].IdleDays));
        var opened = (await client.GetOpenPackagingAsync(new(world.Branch.Id, world.Open, MinDays: 20), 0, 50, Ct)).Value!;
        Assert.Equal((cards[3].Id, "L-7", 20), (Assert.Single(opened.Items).ProductId, opened.Items[0].LotNo, opened.Items[0].AgeDays));
        Assert.Empty((await client.GetOpenPackagingAsync(new(world.Branch.Id, world.Open, MinDays: 21), 0, 50, Ct)).Value!.Items);
        var expired = (await client.GetExpiredReservationsAsync(new(world.Branch.Id, last), 0, 50, Ct)).Value!;
        Assert.Equal((order, 5), (Assert.Single(expired.Items).OrderId, expired.Items[0].DaysOverdue));
        Assert.Empty((await client.GetExpiredReservationsAsync(new(world.Branch.Id, first), 0, 50, Ct)).Value!.Items);

        // Nothing to buy: 2 a month for three months and 8 on the shelf.
        var bought = (await client.GetPurchaseSuggestionAsync(new(cards[1].InternalCode, All: true), 0, 50, Ct)).Value!;
        Assert.Equal((cards[1].Id, 2m, 8m), (Assert.Single(Assert.Single(bought.Items).Cards).ProductId, bought.Items[0].Monthly90, bought.Items[0].Stock.OnHand));
        Assert.Empty((await client.GetPurchaseSuggestionAsync(new(cards[1].InternalCode), 0, 50, Ct)).Value!.Items);
        Assert.Empty((await client.GetPurchaseSuggestionAsync(new(CategoryId: Guid.NewGuid(), All: true), 0, 50, Ct)).Value!.Items);
        var fastest = (await client.GetPurchaseSuggestionAsync(new(All: true, Sort: PurchaseSort.Speed), 0, 50, Ct)).Value!;
        Assert.Equal((4, cards[0].Id, cards[1].Id), (fastest.Total, fastest.Items[0].Cards[0].ProductId, fastest.Items[1].Cards[0].ProductId));
        Assert.Equal([fastest.Items[1].Label], (await client.GetPurchaseSuggestionAsync(new(All: true, Sort: PurchaseSort.Speed), 1, 1, Ct)).Value!.Items.Select(r => r.Label));

        async Task<Guid> CustomerAsync(string name) => (await world.Admin.PostAsync<PartySummary>(
            "/api/parties", new SavePartyRequest(CatalogTestData.NewName(name), PartyKind.Company, IsCustomer: true))).Id;

        async Task<IEnumerable<(Guid, Guid)>> PairsAsync(bool byProduct, SaleReportQuery query, int skip = 0) =>
            (await client.GetSalesAsync(byProduct, query, skip, 50, Ct)).Value!.Items.Select(r => (r.PartyId!.Value, r.ProductId));
    }
}

using System.Reflection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Inventory;

namespace Otomasyon.IntegrationTests;

/// <summary>The web client's distribution list calls against the real API (T2-09), made by reflection as in <see cref="TransferClientTests"/>.</summary>
public sealed class DistributionListClientTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    [Fact]
    public async Task Every_call_reaches_its_endpoint()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var type = Assembly.Load("Otomasyon.Web.Client").GetType("Otomasyon.Web.Client.HttpDistributionListsClient", throwOnError: true)!;
        var client = (IDistributionListsClient)Activator.CreateInstance(type, world.Admin)!;
        var (_, first, _) = await world.PickedOrderAsync(5, 5);
        var (_, second, _) = await world.PickedOrderAsync(3, 3);

        var closing = (await client.CreateAsync(new(StockOperationTestData.NewKey(), world.Branch.Id, [first]))).Value!;
        var closed = (await client.CloseAsync(closing.Header.Id)).Value!;
        var open = (await client.CreateAsync(new(StockOperationTestData.NewKey(), world.Branch.Id, [second]))).Value!;

        Assert.False(closed.Header.IsOpen);
        Assert.Equal([second], (await client.GetAsync(open.Header.Id)).Value!.Orders.Select(o => o.OrderId));
        Assert.Equal("Dağıtım listesi bulunamadı.", (await client.GetAsync(Guid.NewGuid())).ErrorText);

        var here = new DistributionListQuery(world.Branch.Id);
        Assert.Equal([open.Header.Id, closed.Header.Id], await IdsAsync(here));
        Assert.Equal([open.Header.Id], await IdsAsync(here with { State = DistributionListState.Open }));
        Assert.Equal([closed.Header.Id], await IdsAsync(here with { State = DistributionListState.Closed }));
        Assert.Equal([closed.Header.Id], await IdsAsync(here with { Code = closed.Orders[0].Code.ToLowerInvariant() }));
        Assert.Equal([open.Header.Id], await IdsAsync(here with { PartyId = open.Orders[0].PartyId }));
        Assert.Equal([closed.Header.Id], await IdsAsync(here with { Skip = 1, Take = 1 }));

        async Task<IEnumerable<Guid>> IdsAsync(DistributionListQuery query) => (await client.ListAsync(query)).Value!.Items.Select(l => l.Id);
    }
}

using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Web.Ui.Equivalence;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Jobs;
using Otomasyon.Web.Ui.Pending;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The audit of Bekleyen İşler (T2-13, R9): a document that waits for one step stands in every row it belongs to, and once in the
/// badge. The server's own summaries, read by the service the bell reads.
/// </summary>
public sealed class PendingRepeatedTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const string Expired = "ayirma-suresi-dolan";
    private const string Late = "siparis-teslim-gecikti";
    private const string Arrived = "siparis-mal-geldi";
    private const string ToPick = "toplanacak";
    private const string Awaiting = "teslim-bekleyen";

    private static readonly string[] Orders =
        [InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsCreate, PickListPermissions.Execute, InventoryPermissions.ReservationsDeliver];

    private static readonly string[] Transfers =
        [TransferPermissions.View, PickListPermissions.Execute, TransferPermissions.Create, TransferPermissions.Receive, TransferPermissions.Resolve];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateOnly Yesterday => OrderTestData.Today.AddDays(-1);

    /// <summary>The rows and the badge of a user with exactly these permissions, from what the server answers them.</summary>
    private static async Task<(Dictionary<string, int> Rows, int Badge)> PendingAsync(StockWorld world, params string[] permissions)
    {
        using var client = await world.OperatorAsync(permissions);
        static Task<object> Never(string method, object?[] args) => throw new InvalidOperationException(method);
        var pending = new PendingWork(
            Fake.Of<IOrdersClient>(async (_, _) => ApiResult<OrderSummary>.Success((await client.GetFromJsonAsync<OrderSummary>("/api/orders/summary", Ct))!)),
            Fake.Of<ICountsClient>(Never), Fake.Of<IIdentityAdminClient>(Never), Fake.Of<IEquivalenceClient>(Never), Fake.Of<IReceiptsClient>(Never),
            Fake.Of<IPutawayClient>(Never), Fake.Of<ITransfersClient>(async (_, _) => ApiResult<TransferSummary>.Success(await client.TransferSummaryAsync())),
            Fake.Of<IPutBackClient>(Never), Fake.Of<IJobsClient>(Never));
        await pending.UseAsync(permissions.Contains, null);
        Assert.All(pending.Rows, r => Assert.Null(r.Error));
        return (pending.Rows.ToDictionary(r => r.Source.Key, r => r.Count), pending.Total);
    }

    private static Dictionary<string, int> Once(params string[] rows) => rows.ToDictionary(r => r, _ => 1);

    private Task<StockWorld> WorldAsync() => StockWorld.CreateAsync(factory, true, "A-01");

    /// <summary>An order of five on the shelf, of which <paramref name="picked"/> lie in Gidecekler.</summary>
    private static async Task<Guid> OrderAsync(StockWorld world, bool late, decimal picked = 0, string shelf = "A-01")
    {
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(product, shelf, 5);
        var order = (await world.OrderedAsync((product, 5))).Header.Id;
        if (picked > 0)
        {
            var list = await world.Admin.PickListOpenedAsync(order);
            await world.Admin.PickedAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, world.Bin(shelf).Id, picked));
        }

        if (late)
        {
            await world.MoveDeliveryAsync(order, Yesterday);
        }

        return order;
    }

    [Theory]
    [InlineData("O1", true, 0, new[] { Late, ToPick })]
    [InlineData("O2, all picked", true, 5, new[] { Late, Awaiting })]
    [InlineData("O2, half picked", true, 2, new[] { Late, ToPick, Awaiting })]
    [InlineData("O4", false, 2, new[] { ToPick, Awaiting })]
    public async Task A_late_order_to_be_picked_counts_once_in_the_badge(string overlap, bool late, int picked, string[] rows)
    {
        Assert.NotEmpty(overlap);
        var world = await WorldAsync();
        await OrderAsync(world, late, picked);

        var (shown, badge) = await PendingAsync(world, Orders);

        Assert.Equal(Once(rows), shown);
        Assert.Equal(1, badge);
    }

    /// <summary>O3: the goods of a late order came. Once some of it is to be picked too, allocating and picking are two jobs.</summary>
    [Fact]
    public async Task A_late_order_whose_goods_came_counts_once_and_what_is_to_be_picked_of_it_apart()
    {
        var world = await WorldAsync();
        var (missing, there) = ((await world.BearingAsync()).Id, (await world.BearingAsync()).Id);
        var order = (await world.OrderedAsync((missing, 5))).Header.Id;
        await world.MoveDeliveryAsync(order, Yesterday);
        await world.ReceiveAsync(missing, "A-01", 2);
        var (shown, badge) = await PendingAsync(world, Orders);
        Assert.Equal(Once(Late, Arrived), shown);
        Assert.Equal(1, badge);

        await world.ReceiveAsync(there, "A-01", 5);
        var both = (await world.OrderedAsync((missing, 1), (there, 1))).Header.Id;
        await world.MoveDeliveryAsync(both, Yesterday);
        await world.ReceiveAsync(missing, "A-01", 1);
        (shown, badge) = await PendingAsync(world, Orders);

        Assert.Equal((2, 1), (shown[Late], shown[ToPick]));
        Assert.Equal(shown[Arrived] + 1, badge);
    }

    [Fact]
    public async Task Different_documents_stay_as_many_as_they_are()
    {
        var world = await WorldAsync();
        var nothing = (await world.OrderedAsync(((await world.BearingAsync()).Id, 3))).Header.Id;
        await world.MoveDeliveryAsync(nothing, Yesterday);
        await OrderAsync(world, late: false);
        await OrderAsync(world, late: false, picked: 5);
        await OrderAsync(world, late: true, picked: 2);
        await ExpiredAsync(world);

        var (shown, badge) = await PendingAsync(world, Orders);

        Assert.Equal(new Dictionary<string, int> { [Expired] = 1, [Late] = 2, [ToPick] = 2, [Awaiting] = 2 }, shown);
        Assert.Equal(5, badge);
    }

    /// <summary>What a user does not see was never in their sum, so nothing of it is taken off.</summary>
    [Theory]
    [InlineData(new string[0], new[] { Late })]
    [InlineData(new[] { PickListPermissions.Execute }, new[] { Late, ToPick })]
    [InlineData(new[] { InventoryPermissions.ReservationsDeliver }, new[] { Late, Awaiting })]
    [InlineData(new[] { InventoryPermissions.ReservationsCreate }, new[] { Late })]
    public async Task Nothing_is_subtracted_for_a_row_the_user_does_not_see(string[] more, string[] rows)
    {
        var world = await WorldAsync();
        await OrderAsync(world, late: true, picked: 2);

        var (shown, badge) = await PendingAsync(world, [InventoryPermissions.ReservationsView, .. more]);

        Assert.Equal(Once(rows), shown);
        Assert.Equal(1, badge);
    }

    [Fact]
    public async Task Goods_that_came_for_a_late_order_are_subtracted_only_from_who_may_allocate()
    {
        var world = await WorldAsync();
        var product = (await world.BearingAsync()).Id;
        await world.MoveDeliveryAsync((await world.OrderedAsync((product, 5))).Header.Id, Yesterday);
        await world.ReceiveAsync(product, "A-01", 2);

        var (shown, badge) = await PendingAsync(world, InventoryPermissions.ReservationsView);

        Assert.Equal(Once(Late), shown);
        Assert.Equal(1, badge);
    }

    /// <summary>O6: ten asked for, four in Gidecekler. Each row says one, the badge says one.</summary>
    [Fact]
    public async Task A_half_picked_transfer_counts_once()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", 20);
        await route.For(await route.OpenedAsync(new TransferProduct(product, 10))).PickedAsync(product, 4);

        var (shown, badge) = await PendingAsync(route.Source, Transfers);
        Assert.Equal(Once("transfer-toplanacak", "transfer-arac-bekleyen"), shown);
        Assert.Equal(1, badge);

        foreach (var (right, row) in new[] { (PickListPermissions.Execute, "transfer-toplanacak"), (TransferPermissions.Create, "transfer-arac-bekleyen") })
        {
            (shown, badge) = await PendingAsync(route.Source, TransferPermissions.View, right);
            Assert.Equal(Once(row), shown);
            Assert.Equal(1, badge);
        }

        await route.OpenedAsync(new TransferProduct(product, 1));
        (shown, badge) = await PendingAsync(route.Source, Transfers);
        Assert.Equal((2, 1, 2), (shown["transfer-toplanacak"], shown["transfer-arac-bekleyen"], badge));
    }

    /// <summary>Overlaps at two locations: the number of each takes off its own alone.</summary>
    [Fact]
    public async Task With_a_location_chosen_only_its_own_repeats_are_subtracted()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var (depot, shop) = (route.Source, route.Target);
        await OrderAsync(depot, late: true, picked: 2);
        await OrderAsync(depot, late: true);
        await OrderAsync(shop, late: true, shelf: "B-01");
        var (there, back) = ((await depot.BearingAsync()).Id, (await depot.BearingAsync()).Id);
        await depot.ReceiveAsync(there, "A-01", 20);
        await route.For(await route.OpenedAsync(new TransferProduct(there, 10))).PickedAsync(there, 4);
        await route.For(await route.OpenedAsync(new TransferProduct(there, 9))).PickedAsync(there, 3);
        await shop.ReceiveAsync(back, "B-01", 20);
        var other = new TransferRoute(shop, depot, route.Document);
        var opened = await other.OpenedAsync(new TransferProduct(back, 10));
        var list = await shop.Admin.TransferListOpenedAsync(opened.Header.Id);
        await shop.Admin.PickedAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, shop.Bin("B-01").Id, 4));

        async Task<(int Orders, int Transfers)> RepeatedAsync(Guid branchId) => (
            (await depot.Admin.GetFromJsonAsync<OrderSummary>($"/api/orders/summary?branchId={branchId}", Ct))!.Repeated,
            (await depot.Admin.TransferSummaryAsync(branchId)).Repeated);

        // Late, to pick and in Gidecekler repeats twice; late and to pick once.
        var (atDepot, atShop) = (await RepeatedAsync(depot.Branch.Id), await RepeatedAsync(shop.Branch.Id));
        Assert.Equal(((3, 2), (1, 1)), (atDepot, atShop));
    }

    private static async Task<(Guid Id, Guid Product)> ExpiredAsync(StockWorld world, string shelf = "A-01")
    {
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(product, shelf, 5);
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var id = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product, 3)))).Order.Header.Id;
        await world.InventoryAsync(db => db.CustomerOrders.Where(o => o.Id == id).ExecuteUpdateAsync(set => set.SetProperty(o => o.ExpiresAt, Yesterday), Ct));
        return (id, product);
    }

    /// <summary>
    /// O5: the application has no way to bring a reservation's goods into Gidecekler. Only a picking and the arrival of a bound
    /// transfer put goods there; a reservation gets no pick list and cannot fetch.
    /// </summary>
    [Fact]
    public async Task The_goods_of_a_reservation_do_not_reach_Gidecekler()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var world = route.Target;
        var (id, product) = await ExpiredAsync(world, "B-01");
        await route.Source.ReceiveAsync(product, "A-01", 5);

        Assert.Equal([MovementKind.Pick, MovementKind.TransferReceipt], Enum.GetValues<MovementKind>().Where(k => MovementRules.TargetKinds(k).Contains(BinKind.Outgoing)));
        using var list = await world.Admin.OpenPickListAsync(id);
        using var fetch = await world.Admin.OrderActionAsync(id, "fetches", route.Fetch(await world.Admin.ReservationAsync(id), (product, 1)));

        Assert.False(list.IsSuccessStatusCode);
        Assert.False(fetch.IsSuccessStatusCode);
        Assert.Equal((3m, 0m), (await world.InAreaAsync(id, BinKind.Reserved), await world.InAreaAsync(id, BinKind.Outgoing)));
        Assert.Equal(1, (await PendingAsync(world, Orders)).Badge);
    }

    /// <summary>Should a later step ever bring them there (here the engine is told to), the reservation is still one job.</summary>
    [Fact]
    public async Task An_expired_reservation_with_goods_waiting_counts_once()
    {
        var world = await WorldAsync();
        var (id, product) = await ExpiredAsync(world);
        var document = new DocumentRef((await world.OrderRowAsync(id)).DocumentKind, id);
        await world.PostedAsync(new PostingRequest(
            MovementKind.Pick,
            [new PostingLine(product, 1, From: new StockSource(BinId: world.Bin("A-01").Id), To: new StockTarget(world.Area(BinKind.Outgoing).Id, Document: document))],
            Document: document));

        var (shown, badge) = await PendingAsync(world, Orders);

        Assert.Equal(Once(Expired, Awaiting), shown);
        Assert.Equal(1, badge);
        Assert.Equal(1, (await PendingAsync(world, InventoryPermissions.ReservationsView)).Badge);
    }
}

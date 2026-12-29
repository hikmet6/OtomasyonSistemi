using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Counts;
using static Otomasyon.IntegrationTests.CountTestData;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// T2-10, K13: goods found on a shelf they are not booked on are a surplus there and a shortage where they are booked. The approver, and
/// nobody else, is told where else the system has them, so that a moved box is moved in the books instead of losing its batch.
/// </summary>
public sealed class CountReviewElsewhereTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Task<StockWorld> WorldAsync() => StockWorld.CreateAsync(factory, true, "A-01", "A-02", "A-10", "A-9", "Z-01");

    private static (string, decimal)[] Of(CountReviewRow row) => [.. row.Elsewhere.Select(e => (e.BinCode, e.Quantity))];

    [Fact]
    public async Task A_surplus_names_where_else_the_location_has_the_goods()
    {
        var world = await WorldAsync();
        var other = await WorldAsync();
        // Five of it are held for an order in Gidecekler: they are where they belong, with their document.
        var (found, _, _) = await world.PickedOrderAsync(5, 5);
        await world.ReceiveAsync(found, "A-02", 2, condition: world.Boxed);
        await world.ReceiveAsync(found, "A-02", 1, condition: world.Open);
        await world.ReceiveAsync(found, "A-10", 6);
        await world.ReceiveAsync(found, "A-9", 7);
        await world.ReceiveAsync(found, BinAreas.IncomingCode, 4);
        await world.ReceiveAsync(found, "Z-01", 8);
        await other.ReceiveAsync(found, "A-01", 9);
        var missing = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(missing, "A-01", 2);
        await world.ReceiveAsync(missing, "A-02", 2);
        var same = (await world.GreaseAsync()).Id;
        await world.ReceiveAsync(same, "A-01", 1);
        await world.ReceiveAsync(same, "A-02", 1);

        var count = await world.Admin.FinishedAsync(world.Bin("A-01").Id, Pile(found, 3, world.Boxed), Pile(same, 1));
        var review = await world.Admin.ReviewAsync(count.Header.Id);

        // Over every condition, a bin once, in walking order; neither the shelf counted nor another location.
        Assert.Equal([("A-02", 3m), ("A-9", 7m), ("A-10", 6m), ("Z-01", 8m), (BinAreas.IncomingCode, 4m)], Of(review.Rows.Single(r => r.ProductId == found)));
        // A shortage and what matches have nothing to look for.
        Assert.Empty(Of(review.Rows.Single(r => r.ProductId == missing)));
        Assert.Empty(Of(review.Rows.Single(r => r.ProductId == same)));
    }

    /// <summary>Boxes counted as open ones: over in one condition, short in the other. Only what is over is looked for.</summary>
    [Fact]
    public async Task Of_a_product_over_in_one_condition_and_short_in_another_only_the_surplus_names_places()
    {
        var world = await WorldAsync();
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(product, "A-01", 2, condition: world.Boxed);
        await world.ReceiveAsync(product, "A-02", 1, condition: world.Boxed);

        var count = await world.Admin.FinishedAsync(world.Bin("A-01").Id, Pile(product, 2, world.Open));

        var rows = (await world.Admin.ReviewAsync(count.Header.Id)).Rows;
        Assert.Equal([("A-02", 1m)], Of(rows.Single(r => r.Difference > 0)));
        Assert.Empty(Of(rows.Single(r => r.Difference < 0)));
    }

    [Fact]
    public async Task Goods_the_location_has_nowhere_else_name_no_other_place_and_a_bin_that_ran_out_is_none()
    {
        var world = await WorldAsync();
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(product, "A-02", 2);
        await world.Admin.OperatedAsync("/stock/moves", new StockOperationRequest(
            StockOperationTestData.NewKey(), [new OperationLine(product, 2, FromBinId: world.Bin("A-02").Id, ToBinId: world.Bin("A-01").Id)]));

        var count = await world.Admin.FinishedAsync(world.Bin("A-01").Id, Pile(product, 3, world.Unspecified));

        Assert.Empty(Of(Assert.Single((await world.Admin.ReviewAsync(count.Header.Id)).Rows, r => r.Difference > 0)));
    }

    /// <summary>One query for all of them; nothing is asked when nothing is over.</summary>
    [Fact]
    public async Task Any_number_of_surpluses_is_read_with_one_query()
    {
        var world = await WorldAsync();
        async Task<int> CostAsync(string shelf, int products, bool over = true)
        {
            var lines = new List<CountLineInput>();
            for (var i = 0; i < products; i++)
            {
                var product = (await world.GreaseAsync()).Id;
                await world.ReceiveAsync(product, over ? "A-9" : shelf, 2);
                lines.Add(Pile(product, 1));
            }

            var count = await world.Admin.FinishedAsync(world.Bin(shelf).Id, [.. lines]);
            using var commands = new CommandCounter(factory, nameof(InventoryDbContext));
            var review = await world.Admin.ReviewAsync(count.Header.Id);
            Assert.All(review.Rows, r => Assert.Equal(over ? [("A-9", 2m)] : [], Of(r)));
            return commands.Count;
        }

        var one = await CostAsync("A-01", 1);
        Assert.Equal(one, await CostAsync("A-02", 4));
        Assert.Equal(one - 1, await CostAsync("A-10", 4, over: false));
    }

    /// <summary>F-15: both counts given up, the goods moved in the books and both shelves counted again: the batch they were bought in stays.</summary>
    [Fact]
    public async Task Goods_lying_on_the_wrong_shelf_keep_their_batch_when_they_are_moved_instead_of_written_off_and_on()
    {
        var world = await WorldAsync();
        var product = (await world.BearingAsync()).Id;
        var batch = (await world.ReceiveAsync(product, "A-02", 3, condition: world.Boxed, lot: "L-7")).Lines[0].BatchId;
        var over = await world.Admin.FinishedAsync(world.Bin("A-01").Id, Pile(product, 3, world.Boxed));
        var under = await world.Admin.FinishedAsync(world.Bin("A-02").Id);
        Assert.Equal([("A-02", 3m)], Of(Assert.Single((await world.Admin.ReviewAsync(over.Header.Id)).Rows)));
        Assert.Equal(-3, Assert.Single((await world.Admin.ReviewAsync(under.Header.Id)).Rows).Difference);

        foreach (var count in new[] { over, under })
        {
            using var cancelled = await world.Admin.CancelCountAsync(count.Header.Id);
            Assert.True(cancelled.IsSuccessStatusCode);
        }

        await world.Admin.OperatedAsync("/stock/moves", new StockOperationRequest(
            StockOperationTestData.NewKey(), [new OperationLine(product, 3, FromBinId: world.Bin("A-02").Id, ToBinId: world.Bin("A-01").Id)]));
        var (first, second) = (
            await world.Admin.FinishedAsync(world.Bin("A-01").Id, Pile(product, 3, world.Boxed)), await world.Admin.FinishedAsync(world.Bin("A-02").Id));

        Assert.Equal((CountStatus.Approved, CountStatus.Approved),
            ((await world.Admin.CountAsync(first.Header.Id)).Header.Status, (await world.Admin.CountAsync(second.Header.Id)).Header.Status));
        var held = Assert.Single(await world.InventoryAsync(db => db.StockQuants.AsNoTracking().Where(q => q.ProductId == product && q.Quantity > 0).ToListAsync(Ct)));
        Assert.Equal((world.Bin("A-01").Id, batch, 3m), (held.BinId, held.BatchId, held.Quantity));
    }

    /// <summary>F-16: goods allocated to an order and not there: the allocation is cut, and the order's history says so.</summary>
    [Fact]
    public async Task Allocated_goods_approved_as_missing_cut_the_allocation_and_the_order_says_so()
    {
        var world = await WorldAsync();
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(product, "A-01", 5);
        var order = await world.OrderedAsync((product, 5));
        Assert.Equal(5, order.State(product).Allocated);

        var count = await world.Admin.FinishedAsync(world.Bin("A-01").Id, Pile(product, 3, world.Unspecified));
        var movement = (await world.Admin.ApprovedAsItStandsAsync(count.Header.Id)).MovementId;

        var after = await world.Admin.ReservationAsync(order.Header.Id);
        Assert.Equal(3, after.State(product).Allocated);
        var cut = Assert.Single(after.History, h => h.Kind == OrderEventKind.AllocationTrimmed);
        Assert.Equal((product, 5m, 3m, movement), (cut.ProductId!.Value, cut.Previous!.Value, cut.Quantity!.Value, cut.MovementId));
    }

    [Fact]
    public async Task The_approval_view_says_where_else_they_are_and_what_to_do_then()
    {
        var (moved, plain) = (Row(3) with { Elsewhere = [new("AB02", 3), new(BinAreas.IncomingCode, 1.5m)] }, Row(2));

        var html = await DrawnAsync(moved, plain, Row(-1));
        Assert.Contains("Sistemde ayrıca: AB02 (3), Gelenler (1,5)", html, StringComparison.Ordinal);
        Assert.Equal(2, html.Split("Sistemde ayrıca").Length);
        Assert.Contains("Mal yer değiştirdiyse bu sayımı (varsa öbür yerinkini de) iptal edip Raf Taşı yapın, sonra yeniden sayın; parti korunur.", html, StringComparison.Ordinal);

        Assert.DoesNotContain("Mal yer değiştirdiyse", await DrawnAsync(plain), StringComparison.Ordinal);
    }

    private static CountReviewRow Row(decimal difference) =>
        new(Guid.NewGuid(), "RLM-1", "6205", Guid.NewGuid(), "Kutulu", Guid.NewGuid(), "Adet", 10, 10 + difference, difference);

    private static async Task<string> DrawnAsync(params CountReviewRow[] rows)
    {
        await using var screen = ComponentRenderer.CreateFor([InventoryPermissions.CountsApprove], services =>
        {
            services.AddSingleton(Fake.Of<ICountsClient>((_, _) => Task.FromResult<object>(ApiResult<CountReview>.Success(new CountReview(
                new CountListItem(Guid.NewGuid(), "SAY-000013", Guid.NewGuid(), "DEPO", Guid.NewGuid(), "AB01", CountStatus.PendingApproval, default, null, null, 1, false, null),
                [], rows, "stamp", [])))));
            services.AddSingleton(Fake.Of<IStockOperationsClient>((_, _) => Task.FromResult<object>(ApiResult<IReadOnlyList<StockReasonInfo>>.Success([]))));
        });
        return await screen.HtmlAsync(await screen.ShowAsync<CountReviewPanel>(new() { [nameof(CountReviewPanel.CountId)] = Guid.NewGuid() }));
    }
}

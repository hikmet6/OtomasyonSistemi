using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Raf Sorgula's live read (issue 17, K12): the shown shelf's first page is read again and replaces the rows when it is in,
/// a failed read keeps them, and once more than a page is shown the screen offers Yenile instead. Pure, with fake calls.
/// </summary>
public sealed class BinQueryLiveTests
{
    private const int PageSize = 2;

    private static readonly BinInfo Shelf = new(Guid.NewGuid(), Guid.NewGuid(), "DEPO1", BinKind.Shelf, "AB01", null, true, true);

    private static readonly BinContentRow Row = new(
        Guid.NewGuid(), "R-000001", "6204 ZZ", Guid.NewGuid(), Guid.NewGuid(), new DateOnly(2026, 12, 1), Guid.NewGuid(), 1, DocumentRef.None);

    private int stock = 1;
    private bool failing;
    private TaskCompletionSource? laterPages;
    private TaskCompletionSource? firstPage;
    private int reads;

    private BinQuery Query() => new(
        (_, _) => Task.FromResult(ApiResult<BinInfo>.Success(Shelf)),
        async (_, skip, take, _) =>
        {
            Interlocked.Increment(ref reads);
            if (skip > 0 && laterPages is { } gate)
            {
                await gate.Task;
            }

            if (skip == 0 && firstPage is { } first)
            {
                await first.Task;
            }

            return failing
                ? ApiResult<BinContents>.Failed(["Sunucu yok."])
                : ApiResult<BinContents>.Success(new BinContents(Shelf, stock, [.. Enumerable.Repeat(Row, Math.Max(0, Math.Min(take, stock - skip)))]));
        },
        PageSize);

    [Fact]
    public async Task The_shown_shelf_is_read_again_and_its_rows_replaced()
    {
        using var query = Query();
        await query.LoadAsync("B:DEPO1:AB01");
        stock = 2;

        await query.ReloadAsync();

        Assert.Equal((2, 2, false, null), (query.Rows.Count, query.Total, query.Busy, query.Error));
    }

    [Fact]
    public async Task The_shelf_or_a_product_on_it_at_its_location_concerns_the_screen()
    {
        // An allocation changes Satılabilir of a product without touching the shelf (T2-03).
        static LiveSignal Stock(Guid[] products, Guid[] bins, params Guid[] branches) => new(LiveTopic.Stock, products, bins, branches);
        var (branch, elsewhere, other) = (Shelf.BranchId, Guid.NewGuid(), Guid.NewGuid());
        using var query = Query();
        Assert.False(query.Concerns(Stock([Row.ProductId], [Shelf.Id], branch)));

        await query.LoadAsync("B:DEPO1:AB01");

        Assert.True(query.Concerns(Stock([other], [Shelf.Id], branch)));
        Assert.True(query.Concerns(Stock([other, Row.ProductId], [], branch)));
        Assert.True(query.Concerns(LiveSignal.Everything(LiveTopic.Stock)));
        Assert.False(query.Concerns(Stock([Row.ProductId], [], elsewhere)));
        Assert.False(query.Concerns(Stock([other], [Guid.NewGuid()], branch)));
    }

    [Fact]
    public async Task A_failed_read_keeps_the_rows()
    {
        using var query = Query();
        await query.LoadAsync("B:DEPO1:AB01");
        failing = true;

        await query.ReloadAsync();

        Assert.Equal((1, null), (query.Rows.Count, query.Error));
    }

    [Fact]
    public async Task More_than_a_page_shown_leaves_the_rows_for_yenile()
    {
        stock = 3;
        using var query = Query();
        await query.LoadAsync("B:DEPO1:AB01");
        await query.MoreAsync();
        stock = 1;

        await query.ReloadAsync();

        Assert.Equal((3, true), (query.Rows.Count, query.Stale));

        await query.LoadAsync("B:DEPO1:AB01");
        Assert.False(query.Stale);
    }

    [Fact]
    public async Task A_signal_while_daha_fazla_is_in_flight_keeps_both_pages_and_then_offers_yenile()
    {
        stock = 3;
        using var query = Query();
        await query.LoadAsync("B:DEPO1:AB01");
        laterPages = new TaskCompletionSource();
        var more = query.MoreAsync();

        await query.ReloadAsync();
        laterPages.SetResult();
        await more;
        Assert.True(query.TakeReload());
        await query.ReloadAsync();

        Assert.Equal((3, true), (query.Rows.Count, query.Stale));
    }

    [Fact]
    public async Task A_signal_during_the_scan_does_not_hold_back_its_rows_and_is_read_after()
    {
        // The scan answers with its rows first; the screen then starts the read the signal asked for (review 17 fix round
        // N-2).
        using var query = Query();
        firstPage = new TaskCompletionSource();
        var load = query.LoadAsync("B:DEPO1:AB01");

        await query.ReloadAsync();
        firstPage.SetResult();
        Assert.True(await load);

        Assert.Equal((1, 1), (query.Rows.Count, reads));
        Assert.True(query.TakeReload());
        Assert.False(query.TakeReload());
    }
}

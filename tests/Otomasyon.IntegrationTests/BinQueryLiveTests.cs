using Otomasyon.Modules.Inventory.Contracts;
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

    private int stock = 1;
    private bool failing;

    private BinQuery Query() => new(
        (_, _) => Task.FromResult(ApiResult<BinInfo>.Success(Shelf)),
        (_, skip, take, _) => Task.FromResult(failing
            ? ApiResult<BinContents>.Failed(["Sunucu yok."])
            : ApiResult<BinContents>.Success(new BinContents(Shelf, stock, [.. Enumerable.Repeat<BinContentRow>(null!, Math.Max(0, Math.Min(take, stock - skip)))]))),
        PageSize);

    [Fact]
    public async Task The_shown_shelf_is_read_again_and_its_rows_replaced()
    {
        using var query = Query();
        await query.LoadAsync("B:DEPO1:AB01");
        stock = 2;

        Assert.True(await query.ReloadAsync());

        Assert.Equal((2, 2, false, null), (query.Rows.Count, query.Total, query.Busy, query.Error));
    }

    [Fact]
    public async Task A_failed_read_keeps_the_rows()
    {
        using var query = Query();
        await query.LoadAsync("B:DEPO1:AB01");
        failing = true;

        Assert.True(await query.ReloadAsync());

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

        Assert.False(await query.ReloadAsync());

        Assert.Equal(3, query.Rows.Count);
    }
}

using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Raf Sorgula's loads (review 08 platform I1): a slow answer for the shelf scanned first never lands under the shelf
/// scanned second, and a page asked for a bin no longer shown is dropped. Pure; the calls are answered by the test.
/// </summary>
public sealed class BinQueryTests
{
    private readonly Dictionary<string, TaskCompletionSource<ApiResult<BinInfo>>> resolves = [];
    private readonly Dictionary<(Guid Bin, int Skip), TaskCompletionSource<ApiResult<BinContents>>> pages = [];
    private readonly List<CancellationToken> tokens = [];

    private BinQuery Query() => new(
        (label, ct) =>
        {
            tokens.Add(ct);
            return Pending(resolves, label).Task;
        },
        (id, skip, _, ct) =>
        {
            tokens.Add(ct);
            return Pending(pages, (id, skip)).Task;
        },
        pageSize: 2);

    [Fact]
    public Task The_rows_of_the_shelf_scanned_first_never_land_under_the_shelf_scanned_second() => Outside(async () =>
    {
        var query = Query();
        var (first, second) = (Bin("AA01"), Bin("AA02"));

        var loadFirst = query.LoadAsync("B:DEPO1:AA01");
        Answer(resolves, "B:DEPO1:AA01", first);
        var loadSecond = query.LoadAsync("B:DEPO1:AA02");
        Answer(resolves, "B:DEPO1:AA02", second);
        Answer(pages, (second.Id, 0), Contents(second, 1, "RLM-000002"));
        Assert.True(await loadSecond);
        Answer(pages, (first.Id, 0), Contents(first, 5, "RLM-000001", "RLM-000003"));

        Assert.False(await loadFirst);
        Assert.Equal(second.Id, query.Bin!.Id);
        Assert.Equal(["RLM-000002"], query.Rows.Select(r => r.InternalCode));
        Assert.Equal(1, query.Total);
        Assert.True(tokens[0].IsCancellationRequested);
    });

    [Fact]
    public Task A_page_of_a_bin_no_longer_shown_is_dropped() => Outside(async () =>
    {
        var query = Query();
        var (first, second) = (Bin("AA01"), Bin("AA02"));
        var loadFirst = query.LoadAsync("B:DEPO1:AA01");
        Answer(resolves, "B:DEPO1:AA01", first);
        Answer(pages, (first.Id, 0), Contents(first, 4, "RLM-000001", "RLM-000003"));
        await loadFirst;

        var more = query.MoreAsync();
        var loadSecond = query.LoadAsync("B:DEPO1:AA02");
        Answer(resolves, "B:DEPO1:AA02", second);
        Answer(pages, (second.Id, 0), Contents(second, 1, "RLM-000002"));
        await loadSecond;
        Answer(pages, (first.Id, 2), Contents(first, 4, "RLM-000005", "RLM-000007"));
        await more;

        Assert.Equal(["RLM-000002"], query.Rows.Select(r => r.InternalCode));
        Assert.False(query.HasMore);
    });

    [Fact]
    public Task A_page_of_the_bin_shown_is_added_and_a_failed_one_says_why() => Outside(async () =>
    {
        var query = Query();
        var bin = Bin("AA01");
        var load = query.LoadAsync("B:DEPO1:AA01");
        Answer(resolves, "B:DEPO1:AA01", bin);
        Answer(pages, (bin.Id, 0), Contents(bin, 3, "RLM-000001", "RLM-000002"));
        await load;

        var failed = query.MoreAsync();
        Pending(pages, (bin.Id, 2)).SetResult(ApiResult<BinContents>.Failed(["Sunucuya ulaşılamadı."]));
        await failed;
        Assert.Equal("Sunucuya ulaşılamadı.", query.Error);
        Assert.True(query.HasMore);

        pages.Remove((bin.Id, 2));
        var more = query.MoreAsync();
        Answer(pages, (bin.Id, 2), Contents(bin, 3, "RLM-000003"));
        await more;
        Assert.Equal(["RLM-000001", "RLM-000002", "RLM-000003"], query.Rows.Select(r => r.InternalCode));
        Assert.False(query.HasMore);
        Assert.Null(query.Error); // the rows are there
    });

    [Fact]
    public Task Leaving_the_page_cancels_the_scan_in_flight_and_drops_its_answer() => Outside(async () =>
    {
        // Review 08 fix round R7: the page disposes its query, so a scan still running does not finish into a dead page.
        var query = Query();
        var bin = Bin("AA01");
        var load = query.LoadAsync("B:DEPO1:AA01");
        Answer(resolves, "B:DEPO1:AA01", bin);

        query.Dispose();
        Answer(pages, (bin.Id, 0), Contents(bin, 1, "RLM-000001"));

        Assert.False(await load);
        Assert.True(tokens[^1].IsCancellationRequested);
        Assert.Empty(query.Rows);
        await query.MoreAsync();
        Assert.Empty(query.Rows);
    });

    /// <summary>Without a synchronization context an answer runs the waiting load on at once, so the order of the steps is the test's.</summary>
    private static Task Outside(Func<Task> test) => Task.Run(test, TestContext.Current.CancellationToken);

    private static TaskCompletionSource<ApiResult<T>> Pending<TKey, T>(Dictionary<TKey, TaskCompletionSource<ApiResult<T>>> calls, TKey key)
        where TKey : notnull
    {
        if (!calls.TryGetValue(key, out var call))
        {
            calls[key] = call = new TaskCompletionSource<ApiResult<T>>();
        }

        return call;
    }

    private static void Answer<TKey, T>(Dictionary<TKey, TaskCompletionSource<ApiResult<T>>> calls, TKey key, T value)
        where TKey : notnull => Pending(calls, key).SetResult(ApiResult<T>.Success(value));

    private static BinInfo Bin(string code) => new(Guid.NewGuid(), Guid.Empty, "DEPO1", BinKind.Shelf, code, null, true, true);

    private static BinContents Contents(BinInfo bin, int total, params string[] codes) => new(
        bin, total, [.. codes.Select(c => new BinContentRow(Guid.NewGuid(), c, c, Guid.Empty, Guid.Empty, new DateOnly(2026, 12, 1), Guid.Empty, 1, DocumentRef.None))]);
}

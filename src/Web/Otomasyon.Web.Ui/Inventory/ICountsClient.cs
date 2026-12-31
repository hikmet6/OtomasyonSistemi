using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Inventory;

/// <summary>Which counts Raf Sayımı lists: open (counting or waiting, default), waiting, done, cancelled, or all.</summary>
public enum CountState
{
    Open,
    Pending,
    Done,
    Cancelled,
    All,
}

/// <summary>One page of Raf Sayımı's list.</summary>
public sealed record CountListQuery(CountState State = CountState.Open, Guid? BranchId = null, string? Code = null, int Skip = 0, int Take = 50, Guid? BinId = null)
{
    /// <summary>The filters as the Excel export reads them.</summary>
    public string? Filters() => ExcelQuery.Of([("state", State.ToString().ToLowerInvariant()), .. Conditions]);

    public string ToQueryString() => ExcelQuery.Of([("state", State.ToString().ToLowerInvariant()), ("skip", Skip), ("take", Take), .. Conditions])!;

    private (string, object?)[] Conditions => [("branchId", BranchId), ("q", Code), ("binId", BinId)];
}

/// <summary>Sayılmamış raflar: the location, how old a count may be (null: never counted only), and whether empty shelves show.</summary>
public sealed record UncountedQuery(Guid BranchId, int? OlderThanDays = null, bool IncludeEmpty = false)
{
    public string ToQueryString()
    {
        var parts = new List<string> { $"branchId={BranchId}" };
        if (OlderThanDays is { } days)
        {
            parts.Add($"olderThanDays={days}");
        }

        if (IncludeEmpty)
        {
            parts.Add("includeEmpty=true");
        }

        return string.Join("&", parts);
    }
}

/// <summary>One page of the open count tasks (T2-05), the oldest first.</summary>
public sealed record CountTaskQuery(Guid? BranchId = null, int Skip = 0, int Take = 50)
{
    public string ToQueryString() => $"skip={Skip}&take={Take}" + (BranchId is { } branch ? $"&branchId={branch}" : string.Empty);
}

/// <summary>Sayım Farkları: the filters and the page.</summary>
public sealed record CountDifferenceQuery(
    Guid? BranchId = null, DateOnly? From = null, DateOnly? To = null, Guid? ProductId = null, Guid? BinId = null, int Skip = 0, int Take = 100)
{
    /// <summary>The filters as the Excel export reads them.</summary>
    public string? Filters() => ExcelQuery.Of(Conditions);

    public string ToQueryString() => ExcelQuery.Of([("skip", Skip), ("take", Take), .. Conditions])!;

    private (string, object?)[] Conditions =>
        [("branchId", BranchId), ("from", From), ("to", To), ("productId", ProductId), ("binId", BinId)];
}

/// <summary>Bulunamayanlar (T2-05, K14): the filters and the page; no state is every mark.</summary>
public sealed record MissingQuery(
    Guid? BranchId = null, DateOnly? From = null, DateOnly? To = null, Guid? ProductId = null, Guid? BinId = null, ShelfMissState? State = null, int Skip = 0, int Take = 100)
{
    /// <summary>The filters as the Excel export reads them.</summary>
    public string? Filters() => ExcelQuery.Of(Conditions);

    public string ToQueryString() => ExcelQuery.Of([("skip", Skip), ("take", Take), .. Conditions])!;

    private (string, object?)[] Conditions =>
        [("branchId", BranchId), ("from", From), ("to", To), ("productId", ProductId), ("binId", BinId),
            ("state", State is { } state ? StateName(state) : null)];

    /// <summary>The state as the API reads it.</summary>
    public static string StateName(ShelfMissState state) => state.ToString().ToLowerInvariant();
}

/// <summary>
/// The count API of issue 12 (Raf Sayımı, Sayım Farkları) as the screens use it. Every call returns a result instead of
/// throwing. The counter's reads are blind; only <see cref="GetReviewAsync"/> carries the system's quantities.
/// </summary>
public interface ICountsClient
{
    Task<ApiResult<CountDetail>> StartAsync(StartCountRequest request);

    Task<ApiResult<CountList>> ListAsync(CountListQuery query, CancellationToken cancellationToken = default);

    Task<ApiResult<CountSummary>> GetSummaryAsync(Guid? branchId);

    Task<ApiResult<UncountedBinList>> GetUncountedAsync(UncountedQuery query, CancellationToken cancellationToken = default);

    Task<ApiResult<CountTaskList>> GetTasksAsync(CountTaskQuery query, CancellationToken cancellationToken = default);

    Task<ApiResult<CountDetail>> GetAsync(Guid id);

    Task<ApiResult<CountDetail>> AddLinesAsync(Guid id, AddCountLinesRequest request);

    Task<ApiResult<CountDetail>> ChangeLineAsync(Guid id, Guid lineId, ChangeCountLineRequest request);

    Task<ApiResult> DeleteLineAsync(Guid id, Guid lineId);

    Task<ApiResult<SubmitCountResult>> SubmitAsync(Guid id, SubmitCountRequest request);

    Task<ApiResult<CountReview>> GetReviewAsync(Guid id);

    Task<ApiResult<ApproveCountResult>> ApproveAsync(Guid id, ApproveCountRequest request);

    Task<ApiResult<CountDetail>> ReturnAsync(Guid id, ReturnCountRequest request);

    Task<ApiResult<CountDetail>> CancelAsync(Guid id, CancelCountRequest request);

    Task<ApiResult<CountDifferenceList>> GetDifferencesAsync(CountDifferenceQuery query, CancellationToken cancellationToken = default);

    Task<ApiResult<MissingList>> GetMissingAsync(MissingQuery query, CancellationToken cancellationToken = default);
}

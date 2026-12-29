using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Inventory;

/// <summary>One page of the full counts, the open ones first, then the newest.</summary>
public sealed record CountRoundQuery(Guid? BranchId = null, int Skip = 0, int Take = 50)
{
    public string ToQueryString() => $"skip={Skip}&take={Take}" + (BranchId is { } branch ? $"&branchId={branch}" : string.Empty);
}

/// <summary>The full counts of T2-10 (Tam sayım, K7) as the screens read and write them; the places are counted through <see cref="ICountsClient"/>.</summary>
public interface ICountRoundsClient
{
    Task<ApiResult<CountRoundPage>> ListAsync(CountRoundQuery query);

    Task<ApiResult<CountRoundDetail>> GetAsync(Guid id);

    /// <summary>Begins one; the same key again is answered with the one it began.</summary>
    Task<ApiResult<CountRoundDetail>> StartAsync(StartCountRoundRequest request);

    /// <summary>"Tam sayımı bitir"; an ended one is answered as it is.</summary>
    Task<ApiResult<CountRoundDetail>> CloseAsync(Guid id, CloseCountRoundRequest request);
}

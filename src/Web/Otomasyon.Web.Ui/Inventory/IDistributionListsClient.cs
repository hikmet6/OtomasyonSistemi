using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Inventory;

/// <summary>Which lists are shown: all of them (default), the open or the closed ones.</summary>
public enum DistributionListState
{
    All,
    Open,
    Closed,
}

/// <summary>One page of Dağıtım Listeleri; <see cref="Code"/> is a part of a list's or an order's code.</summary>
public sealed record DistributionListQuery(
    Guid? BranchId = null, DistributionListState State = DistributionListState.All, string? Code = null, Guid? PartyId = null, int Skip = 0, int Take = 50)
{
    public string ToQueryString()
    {
        var parts = new List<string> { $"skip={Skip}", $"take={Take}" };
        if (BranchId is { } branch)
        {
            parts.Add($"branchId={branch}");
        }

        if (State != DistributionListState.All)
        {
            parts.Add(State == DistributionListState.Open ? "open=true" : "open=false");
        }

        if (!string.IsNullOrWhiteSpace(Code))
        {
            parts.Add($"code={Uri.EscapeDataString(Code.Trim())}");
        }

        if (PartyId is { } party)
        {
            parts.Add($"partyId={party}");
        }

        return string.Join("&", parts);
    }
}

/// <summary>The distribution lists of T2-09 (Dağıtım listesi, K7) as the screens read and write them; their orders are delivered through the orders' client.</summary>
public interface IDistributionListsClient
{
    Task<ApiResult<DistributionListPage>> ListAsync(DistributionListQuery query);

    Task<ApiResult<DistributionListDetail>> GetAsync(Guid id);

    /// <summary>Makes a list of orders; the same key and body again is answered with the list it made.</summary>
    Task<ApiResult<DistributionListDetail>> CreateAsync(CreateDistributionListRequest request);

    /// <summary>"Listeyi kapat"; a closed list is answered as it is.</summary>
    Task<ApiResult<DistributionListDetail>> CloseAsync(Guid id);
}

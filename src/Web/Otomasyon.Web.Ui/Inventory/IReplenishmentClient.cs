using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Inventory;

/// <summary>The two halves of the min/max report.</summary>
public enum MinMaxKind
{
    Below,
    Above,
}

/// <summary>One page of Min Altı / Maks Üstü; without a location every one the user sees.</summary>
public sealed record MinMaxQuery(MinMaxKind Kind = MinMaxKind.Below, Guid? BranchId = null, string? Text = null, int Skip = 0, int Take = 50)
{
    public string KindName => Kind.ToString().ToLowerInvariant();

    public string ToQueryString() => $"kind={KindName}&" + OutgoingTransferQuery.Place(BranchId, Text, Skip, Take);
}

/// <summary>The replenishment API of T2-07 as the screens use it; it only reads. Every call returns a result instead of throwing.</summary>
public interface IReplenishmentClient
{
    /// <summary>What to send from one location to another, by a part of its code when <paramref name="text"/> says one.</summary>
    Task<ApiResult<ReplenishmentList>> GetSuggestionsAsync(Guid sourceBranchId, Guid targetBranchId, string? text);

    /// <summary>The cards outside their levels.</summary>
    Task<ApiResult<MinMaxList>> GetLevelsAsync(MinMaxQuery query);
}

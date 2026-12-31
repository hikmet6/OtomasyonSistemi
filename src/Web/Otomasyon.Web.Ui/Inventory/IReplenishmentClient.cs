using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Excel;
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

    /// <summary>The filters as the Excel export reads them. The list names them in its own order below: a filter added to one belongs in the other.</summary>
    public string? Filters() => ExcelQuery.Of(("branchId", BranchId), ("kind", KindName), ("q", Text));

    public string ToQueryString() => ExcelQuery.Of(("kind", KindName), ("skip", Skip), ("take", Take), ("branchId", BranchId), ("q", Text))!;
}

/// <summary>The replenishment API of T2-07 as the screens use it; it only reads. Every call returns a result instead of throwing.</summary>
public interface IReplenishmentClient
{
    /// <summary>What to send from one location to another, by a part of its code when <paramref name="text"/> says one.</summary>
    Task<ApiResult<ReplenishmentList>> GetSuggestionsAsync(Guid sourceBranchId, Guid targetBranchId, string? text);

    /// <summary>The cards outside their levels.</summary>
    Task<ApiResult<MinMaxList>> GetLevelsAsync(MinMaxQuery query);
}

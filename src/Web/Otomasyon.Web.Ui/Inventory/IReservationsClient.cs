using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Inventory;

/// <summary>Which reservations Ayrılanlar lists: open (default), past their last day, closed, or all.</summary>
public enum ReservationState
{
    Open,
    Expired,
    Closed,
    All,
}

/// <summary>One page of Ayrılanlar.</summary>
public sealed record ReservationListQuery(
    ReservationState State = ReservationState.Open, Guid? BranchId = null, Guid? PartyId = null, string? Code = null, int Skip = 0, int Take = 50)
{
    public string ToQueryString()
    {
        var parts = new List<string> { $"state={State.ToString().ToLowerInvariant()}", $"skip={Skip}", $"take={Take}" };
        if (BranchId is { } branch)
        {
            parts.Add($"branchId={branch}");
        }

        if (PartyId is { } party)
        {
            parts.Add($"partyId={party}");
        }

        if (!string.IsNullOrWhiteSpace(Code))
        {
            parts.Add($"q={Uri.EscapeDataString(Code.Trim())}");
        }

        return string.Join("&", parts);
    }
}

/// <summary>
/// The reservation API of issue 11 (Ayırma, Ayrılanlar) as the screens use it. Every call returns a result instead of
/// throwing; a write answers with the reservation as it now stands.
/// </summary>
public interface IReservationsClient
{
    Task<ApiResult<ReservationOperationResult>> CreateAsync(CreateReservationRequest request);

    Task<ApiResult<ReservationOperationResult>> AddLinesAsync(Guid id, AddReservationLinesRequest request);

    Task<ApiResult<ReservationOperationResult>> DeliverAsync(Guid id, DeliverReservationRequest request);

    Task<ApiResult<ReservationOperationResult>> CancelAsync(Guid id, CancelReservationRequest request);

    Task<ApiResult<ReservationDetail>> ExtendAsync(Guid id, ExtendReservationRequest request);

    Task<ApiResult<ReservationList>> ListAsync(ReservationListQuery query, CancellationToken cancellationToken = default);

    Task<ApiResult<ReservationSummary>> GetSummaryAsync(Guid? branchId);

    Task<ApiResult<ReservationDetail>> GetAsync(Guid id);
}

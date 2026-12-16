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

/// <summary>
/// The names of <see cref="ReservationState"/> in Ayrılanlar' address (<c>/ayrilanlar?durum=suresi-dolan</c>, issue 16b), so
/// Bekleyen İşler opens the list at its state.
/// </summary>
public static class ReservationStates
{
    public static string AddressName(ReservationState state) => state switch
    {
        ReservationState.Open => "acik",
        ReservationState.Expired => "suresi-dolan",
        ReservationState.Closed => "kapali",
        _ => "tumu",
    };

    /// <summary>The state an address names; null for none or an unknown name, which the page ignores.</summary>
    public static ReservationState? FromAddress(string? text) => text switch
    {
        "acik" => ReservationState.Open,
        "suresi-dolan" => ReservationState.Expired,
        "kapali" => ReservationState.Closed,
        "tumu" => ReservationState.All,
        _ => null,
    };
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

using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Inventory;

/// <summary>Which transfers Transferler shows: what the chosen location sends (Giden), what comes to it (Gelen), or both.</summary>
public enum TransferDirection
{
    All,
    Out,
    In,
}

/// <summary>Where the shown transfers stand; the names are the API's own.</summary>
public enum TransferState
{
    Open,
    Preparing,
    OnTheWay,
    Closed,
    All,

    /// <summary>Preparing, and something of what was asked for is not picked yet; where the user works at the sender.</summary>
    ToPick,

    /// <summary>Goods wait in Gidecekler for the vehicle; where the user works at the sender.</summary>
    AwaitingVehicle,

    /// <summary>A vehicle nothing was taken over from yet; where the user works at the receiver.</summary>
    Incoming,

    /// <summary>Goods that did not come, or surplus goods reported; where the user works at the sender.</summary>
    Difference,
}

/// <summary>The states as addresses name them (<c>/transferler?durum=</c>), for the links of Bekleyen İşler.</summary>
public static class TransferStates
{
    private static readonly Dictionary<string, TransferState> names = new(StringComparer.Ordinal)
    {
        ["acik"] = TransferState.Open,
        ["hazirlaniyor"] = TransferState.Preparing,
        ["yolda"] = TransferState.OnTheWay,
        ["biten"] = TransferState.Closed,
        ["tumu"] = TransferState.All,
        ["toplanacak"] = TransferState.ToPick,
        ["arac-bekleyen"] = TransferState.AwaitingVehicle,
        ["gelecek"] = TransferState.Incoming,
        ["fark"] = TransferState.Difference,
    };

    /// <summary>The state an address names; null for none or an unknown name, which the page ignores.</summary>
    public static TransferState? FromAddress(string? text) => text is not null && names.TryGetValue(text, out var state) ? state : null;

    public static string AddressName(TransferState state) => names.Single(n => n.Value == state).Key;
}

/// <summary>The directions as addresses name them (<c>/transferler?yon=</c>); both together have no name.</summary>
public static class TransferDirections
{
    /// <summary>The direction an address names; both for none or an unknown name.</summary>
    public static TransferDirection FromAddress(string? text) => text switch
    {
        "giden" => TransferDirection.Out,
        "gelen" => TransferDirection.In,
        _ => TransferDirection.All,
    };

    public static string? AddressName(TransferDirection direction) => direction switch
    {
        TransferDirection.Out => "giden",
        TransferDirection.In => "gelen",
        _ => null,
    };
}

/// <summary>One page of Transferler; <see cref="Code"/> finds a transfer's number.</summary>
public sealed record TransferQuery(
    TransferState State = TransferState.Open, TransferDirection Direction = TransferDirection.All, Guid? BranchId = null, string? Code = null, int Skip = 0, int Take = 50)
{
    public string ToQueryString() =>
        $"state={State.ToString().ToLowerInvariant()}&direction={Direction.ToString().ToLowerInvariant()}&" + OutgoingTransferQuery.Place(BranchId, Code, Skip, Take);
}

/// <summary>One page of the transfers whose picked goods wait for the vehicle in Gidecekler.</summary>
public sealed record OutgoingTransferQuery(Guid? BranchId = null, string? Code = null, int Skip = 0, int Take = 50)
{
    public string ToQueryString() => Place(BranchId, Code, Skip, Take);

    internal static string Place(Guid? branchId, string? code, int skip, int take)
    {
        var parts = new List<string> { $"skip={skip}", $"take={take}" };
        if (branchId is { } branch)
        {
            parts.Add($"branchId={branch}");
        }

        if (!string.IsNullOrWhiteSpace(code))
        {
            parts.Add($"q={Uri.EscapeDataString(code.Trim())}");
        }

        return string.Join("&", parts);
    }
}

/// <summary>
/// The transfer API of T2-06 as the screens use it. Every call returns a result instead of throwing; a write answers with the
/// transfer as it now stands.
/// </summary>
public interface ITransfersClient
{
    Task<ApiResult<TransferDetail>> OpenAsync(OpenTransferRequest request);

    Task<ApiResult<TransferPage>> ListAsync(TransferQuery query);

    Task<ApiResult<OutgoingTransferPage>> ListOutgoingAsync(OutgoingTransferQuery query);

    /// <summary>The counts of Bekleyen İşler; null asks every location the user can see.</summary>
    Task<ApiResult<TransferSummary>> GetSummaryAsync(Guid? branchId);

    Task<ApiResult<TransferDetail>> GetAsync(Guid id);

    /// <summary>A dispatch slip of the transfer, as it is printed.</summary>
    Task<ApiResult<DispatchSlip>> GetSlipAsync(Guid id, Guid slipId);

    /// <summary>"Rafa geri al" of picked goods, while the vehicle has not left.</summary>
    Task<ApiResult<TransferOperationResult>> ReturnAsync(Guid id, ReturnTransferRequest request);

    /// <summary>"Araç çıktı".</summary>
    Task<ApiResult<TransferOperationResult>> DispatchAsync(Guid id, DispatchTransferRequest request);

    /// <summary>"Teslim al".</summary>
    Task<ApiResult<TransferOperationResult>> ReceiveAsync(Guid id, ReceiveTransferRequest request);

    /// <summary>"Depoya gönder": a transfer opened with its goods taken from Gelenler, together.</summary>
    Task<ApiResult<TransferOperationResult>> SendIncomingAsync(SendIncomingRequest request);

    /// <summary>"Gönderende kalmış": goods on the way lie at the sender after all.</summary>
    Task<ApiResult<TransferOperationResult>> KeepAsync(Guid id, KeepTransferRequest request);

    /// <summary>"Kayıp": goods on the way leave the stock.</summary>
    Task<ApiResult<TransferOperationResult>> LoseAsync(Guid id, LoseTransferRequest request);

    /// <summary>"Fazla mal bildir": the receiver has goods nobody sent; nothing moves.</summary>
    Task<ApiResult<TransferDetail>> ReportSurplusAsync(Guid id, ReportSurplusRequest request);

    /// <summary>"Sevke ekle": the reported goods leave the sender with a slip of their own.</summary>
    Task<ApiResult<TransferOperationResult>> AddSurplusAsync(Guid id, Guid surplusId, AddSurplusRequest request);

    /// <summary>"Reddet": the reported goods are not the sender's; the same reason sent again is answered as done.</summary>
    Task<ApiResult<TransferDetail>> RejectSurplusAsync(Guid id, Guid surplusId, RejectSurplusRequest request);

    /// <summary>Cancelled again with the same reason after a lost answer it changes nothing, so it has no key.</summary>
    Task<ApiResult<TransferDetail>> CancelAsync(Guid id, CancelTransferRequest request);
}

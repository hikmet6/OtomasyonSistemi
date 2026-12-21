using System.Globalization;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Inventory;

/// <summary>Which receipts Gelenler &amp; Mal Kabul lists (K2): open (default), waiting for the control, with a discrepancy, closed, cancelled, all.</summary>
public enum ReceiptState
{
    Open,
    Awaiting,
    Discrepancy,
    Closed,
    Cancelled,
    All,
}

/// <summary>The states' names in the address (<c>?durum=kontrol-bekleyen</c>) and on the API.</summary>
public static class ReceiptStates
{
    public static string ApiName(ReceiptState state) => state.ToString().ToLowerInvariant();

    public static string AddressName(ReceiptState state) => state switch
    {
        ReceiptState.Awaiting => "kontrol-bekleyen",
        ReceiptState.Discrepancy => "uyusmazlik",
        ReceiptState.Closed => "kapanan",
        ReceiptState.Cancelled => "iptal",
        ReceiptState.All => "tumu",
        _ => "acik",
    };

    public static ReceiptState? FromAddress(string? name) =>
        Enum.GetValues<ReceiptState>().Cast<ReceiptState?>().FirstOrDefault(s => AddressName(s!.Value) == name);
}

/// <summary>The filters of the receipt lists (Liste and Ayrıntılı Liste) and their page.</summary>
public sealed record ReceiptListQuery(
    ReceiptState State = ReceiptState.Open, Guid? BranchId = null, Guid? SupplierId = null, DateOnly? From = null, DateOnly? To = null,
    Guid? ProductId = null, string? Text = null, int Skip = 0, int Take = 50)
{
    public string ToQueryString()
    {
        var parts = new List<string> { $"state={ReceiptStates.ApiName(State)}", $"skip={Skip}", $"take={Take}" };
        ReceiptQueries.Add(parts, "branchId", BranchId);
        ReceiptQueries.Add(parts, "supplierId", SupplierId);
        ReceiptQueries.Add(parts, "from", From);
        ReceiptQueries.Add(parts, "to", To);
        ReceiptQueries.Add(parts, "productId", ProductId);
        if (!string.IsNullOrWhiteSpace(Text))
        {
            parts.Add($"q={Uri.EscapeDataString(Text.Trim())}");
        }

        return string.Join("&", parts);
    }
}

/// <summary>Which discrepancies Uyuşmazlıklar lists: open (open or waiting to be returned, default), decided, all.</summary>
public enum DiscrepancyState
{
    Open,
    Decided,
    All,
}

/// <summary>The filters of Uyuşmazlıklar and its page.</summary>
public sealed record DiscrepancyQuery(
    DiscrepancyState State = DiscrepancyState.Open, Guid? BranchId = null, DiscrepancyType? Type = null, Guid? SupplierId = null,
    DateOnly? From = null, DateOnly? To = null, Guid? ProductId = null, int Skip = 0, int Take = 50)
{
    public string ToQueryString()
    {
        var parts = new List<string> { $"state={State.ToString().ToLowerInvariant()}", $"skip={Skip}", $"take={Take}" };
        ReceiptQueries.Add(parts, "branchId", BranchId);
        if (Type is { } type)
        {
            parts.Add($"type={type}");
        }

        ReceiptQueries.Add(parts, "supplierId", SupplierId);
        ReceiptQueries.Add(parts, "from", From);
        ReceiptQueries.Add(parts, "to", To);
        ReceiptQueries.Add(parts, "productId", ProductId);
        return string.Join("&", parts);
    }
}

internal static class ReceiptQueries
{
    public static void Add(List<string> parts, string name, Guid? id)
    {
        if (id is { } value)
        {
            parts.Add($"{name}={value}");
        }
    }

    public static void Add(List<string> parts, string name, DateOnly? day)
    {
        if (day is { } value)
        {
            parts.Add($"{name}={value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}");
        }
    }
}

/// <summary>
/// The goods receipt API of T2-01 (Gelenler &amp; Mal Kabul, Uyuşmazlıklar) as the screens use it. Every call returns a result
/// instead of throwing.
/// </summary>
public interface IReceiptsClient
{
    Task<ApiResult<ReceiptDetail>> OpenAsync(OpenReceiptRequest request);

    Task<ApiResult<ReceiptList>> ListAsync(ReceiptListQuery query, CancellationToken cancellationToken = default);

    Task<ApiResult<ReceiptLineList>> ListLinesAsync(ReceiptListQuery query, CancellationToken cancellationToken = default);

    Task<ApiResult<ReceiptSummary>> GetSummaryAsync(Guid? branchId);

    Task<ApiResult<ReceiptDetail>> GetAsync(Guid id);

    Task<ApiResult<ReceiptDetail>> ChangeAsync(Guid id, ChangeReceiptRequest request);

    Task<ApiResult<ReceiptDetail>> SaveLineAsync(Guid id, Guid lineId, SaveReceiptLineRequest request);

    Task<ApiResult<ReceiptDetail>> DeleteLineAsync(Guid id, Guid lineId);

    Task<ApiResult<ReceiptDetail>> ControlAsync(Guid id, FinishControlRequest request);

    Task<ApiResult<ReceiptDetail>> CancelAsync(Guid id, CancelReceiptRequest request);

    Task<ApiResult<ReceiptDetail>> DecideAsync(Guid id, Guid discrepancyId, DecideDiscrepancyRequest request);

    Task<ApiResult<ReceiptDetail>> ReturnedAsync(Guid id, Guid discrepancyId, DiscrepancyStepRequest request);

    Task<ApiResult<ReceiptDetail>> WithdrawAsync(Guid id, Guid discrepancyId, DiscrepancyStepRequest request);

    Task<ApiResult<ReceiptDetail>> UndoAsync(Guid id, Guid discrepancyId, UndoDiscrepancyRequest request);

    Task<ApiResult<DiscrepancyList>> GetDiscrepanciesAsync(DiscrepancyQuery query, CancellationToken cancellationToken = default);
}

using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Inventory;

/// <summary>
/// Which orders and reservations the list shows: open (default), reservations past their last day, orders past their
/// delivery date, orders waiting for goods that are there, orders with goods to pick (T2-04), closed, or all.
/// </summary>
public enum OrderState
{
    Open,
    Expired,
    Overdue,
    Arrived,
    ToPick,
    Closed,
    All,
}

/// <summary>
/// The names of <see cref="OrderState"/> in the list's address (<c>/siparisler?durum=suresi-dolan</c>, issue 16b), so
/// Bekleyen İşler opens the list at its state.
/// </summary>
public static class OrderStates
{
    public static string AddressName(OrderState state) => state switch
    {
        OrderState.Open => "acik",
        OrderState.Expired => "suresi-dolan",
        OrderState.Overdue => "teslim-gecikti",
        OrderState.Arrived => "mal-geldi",
        OrderState.ToPick => "toplanacak",
        OrderState.Closed => "kapali",
        _ => "tumu",
    };

    /// <summary>The state an address names; null for none or an unknown name, which the page ignores.</summary>
    public static OrderState? FromAddress(string? text) => text switch
    {
        "acik" => OrderState.Open,
        "suresi-dolan" => OrderState.Expired,
        "teslim-gecikti" => OrderState.Overdue,
        "mal-geldi" => OrderState.Arrived,
        "toplanacak" => OrderState.ToPick,
        "kapali" => OrderState.Closed,
        "tumu" => OrderState.All,
        _ => null,
    };
}

/// <summary>One page of orders and reservations; <see cref="Type"/> null lists both.</summary>
public sealed record OrderListQuery(
    OrderState State = OrderState.Open, Guid? BranchId = null, Guid? PartyId = null, string? Code = null, int Skip = 0, int Take = 50,
    CustomerOrderType? Type = null)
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

        if (Type is { } type)
        {
            parts.Add($"type={type}");
        }

        if (!string.IsNullOrWhiteSpace(Code))
        {
            parts.Add($"q={Uri.EscapeDataString(Code.Trim())}");
        }

        return string.Join("&", parts);
    }
}

/// <summary>One page of Gidecekler ve Teslim (T2-04): the documents with goods in Gidecekler, those in Ayrılanlar too when asked.</summary>
public sealed record OutgoingQuery(Guid? BranchId = null, Guid? PartyId = null, bool IncludeReserved = false, string? Code = null, int Skip = 0, int Take = 50)
{
    public string ToQueryString()
    {
        var parts = new List<string> { $"skip={Skip}", $"take={Take}" };
        if (BranchId is { } branch)
        {
            parts.Add($"branchId={branch}");
        }

        if (PartyId is { } party)
        {
            parts.Add($"partyId={party}");
        }

        if (IncludeReserved)
        {
            parts.Add("includeReserved=true");
        }

        if (!string.IsNullOrWhiteSpace(Code))
        {
            parts.Add($"q={Uri.EscapeDataString(Code.Trim())}");
        }

        return string.Join("&", parts);
    }
}

/// <summary>
/// The customer order API (T2-03; the reservations of issue 11) as the screens use it. Every call returns a result instead
/// of throwing; a write answers with the document as it now stands.
/// </summary>
public interface IOrdersClient
{
    Task<ApiResult<OrderOperationResult>> CreateAsync(CreateOrderRequest request);

    Task<ApiResult<OrderOperationResult>> AddLinesAsync(Guid id, AddOrderLinesRequest request);

    /// <summary>Priority, delivery date and note.</summary>
    Task<ApiResult<OrderOperationResult>> UpdateAsync(Guid id, UpdateOrderRequest request);

    /// <summary>Ayırma → Sipariş, one way.</summary>
    Task<ApiResult<OrderOperationResult>> ConvertAsync(Guid id, ConvertOrderRequest request);

    /// <summary>"Tahsis et": what is free to what waits.</summary>
    Task<ApiResult<OrderOperationResult>> AllocateAsync(Guid id, AllocateOrderRequest request);

    Task<ApiResult<OrderOperationResult>> ChangeQuantitiesAsync(Guid id, ChangeOrderQuantitiesRequest request);

    /// <summary>"Depodan getir" (T2-08): asks another location for goods the order waits for; the answer names the transfer.</summary>
    Task<ApiResult<OrderOperationResult>> FetchAsync(Guid id, FetchOrderRequest request);

    /// <summary>"İsteği geri çek": gives up a transfer nothing of which is picked yet.</summary>
    Task<ApiResult<OrderOperationResult>> WithdrawFetchAsync(Guid id, Guid transferId, WithdrawFetchRequest request);

    /// <summary>The prices of the document by themselves (T2-04, K20); written sales keep theirs.</summary>
    Task<ApiResult<OrderOperationResult>> ChangePricesAsync(Guid id, ChangeOrderPricesRequest request);

    Task<ApiResult<OrderOperationResult>> CancelAsync(Guid id, CancelOrderRequest request);

    Task<ApiResult<OrderOperationResult>> DeliverAsync(Guid id, DeliverOrderRequest request);

    Task<ApiResult<OrderOperationResult>> ReturnAsync(Guid id, ReturnOrderRequest request);

    Task<ApiResult<OrderDetail>> ExtendAsync(Guid id, ExtendOrderRequest request);

    Task<ApiResult<OrderList>> ListAsync(OrderListQuery query, CancellationToken cancellationToken = default);

    /// <summary>The documents whose goods wait for delivery (T2-04).</summary>
    Task<ApiResult<OutgoingOrderPage>> ListOutgoingAsync(OutgoingQuery query, CancellationToken cancellationToken = default);

    Task<ApiResult<OrderSummary>> GetSummaryAsync(Guid? branchId);

    Task<ApiResult<OrderDetail>> GetAsync(Guid id);
}

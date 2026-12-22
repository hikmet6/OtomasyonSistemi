using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Inventory;

/// <summary>Which reservations Ayrılanlar lists: open (default), past their last day, closed, or all.</summary>
public enum OrderState
{
    Open,
    Expired,
    Closed,
    All,
}

/// <summary>
/// The names of <see cref="OrderState"/> in Ayrılanlar' address (<c>/siparisler?durum=suresi-dolan</c>, issue 16b), so
/// Bekleyen İşler opens the list at its state.
/// </summary>
public static class OrderStates
{
    public static string AddressName(OrderState state) => state switch
    {
        OrderState.Open => "acik",
        OrderState.Expired => "suresi-dolan",
        OrderState.Closed => "kapali",
        _ => "tumu",
    };

    /// <summary>The state an address names; null for none or an unknown name, which the page ignores.</summary>
    public static OrderState? FromAddress(string? text) => text switch
    {
        "acik" => OrderState.Open,
        "suresi-dolan" => OrderState.Expired,
        "kapali" => OrderState.Closed,
        "tumu" => OrderState.All,
        _ => null,
    };
}

/// <summary>One page of Ayrılanlar.</summary>
public sealed record OrderListQuery(
    OrderState State = OrderState.Open, Guid? BranchId = null, Guid? PartyId = null, string? Code = null, int Skip = 0, int Take = 50)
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
public interface IOrdersClient
{
    Task<ApiResult<OrderOperationResult>> CreateAsync(CreateOrderRequest request);

    Task<ApiResult<OrderOperationResult>> AddLinesAsync(Guid id, AddOrderLinesRequest request);

    Task<ApiResult<OrderOperationResult>> DeliverAsync(Guid id, DeliverOrderRequest request);

    Task<ApiResult<OrderOperationResult>> ReturnAsync(Guid id, ReturnOrderRequest request);

    Task<ApiResult<OrderDetail>> ExtendAsync(Guid id, ExtendOrderRequest request);

    Task<ApiResult<OrderList>> ListAsync(OrderListQuery query, CancellationToken cancellationToken = default);

    Task<ApiResult<OrderSummary>> GetSummaryAsync(Guid? branchId);

    Task<ApiResult<OrderDetail>> GetAsync(Guid id);
}

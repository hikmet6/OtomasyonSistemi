using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Reports;

namespace Otomasyon.Web.Client;

/// <summary>The report API (issue 15) over the browser's HTTP stack.</summary>
internal sealed class HttpReportsClient(HttpClient http) : IReportsClient
{
    private const string NotFound = "Hareket bulunamadı.";

    private readonly ApiHttp api = new(http);

    public Task<ApiResult<IReadOnlyList<ReportBranchInfo>>> GetBranchesAsync() =>
        api.GetListAsync<ReportBranchInfo>("api/reports/branches");

    public Task<ApiResult<MovementList>> GetMovementsAsync(MovementQuery query, int skip, int take, CancellationToken cancellationToken = default) =>
        api.GetAsync<MovementList>(Url("api/reports/movements", query.Filters(), skip, take), cancellationToken);

    public Task<ApiResult<MovementLineList>> GetMovementLinesAsync(MovementQuery query, int skip, int take, CancellationToken cancellationToken = default) =>
        api.GetAsync<MovementLineList>(Url("api/reports/movement-lines", query.Filters(), skip, take), cancellationToken);

    public Task<ApiResult<MovementDetail>> GetMovementAsync(Guid id, int skip, int take, CancellationToken cancellationToken = default) =>
        api.GetAsync<MovementDetail>(Url($"api/reports/movements/{id}", null, skip, take), cancellationToken, NotFound);

    public Task<ApiResult<IReadOnlyList<MovementUserInfo>>> GetMovementUsersAsync() =>
        api.GetListAsync<MovementUserInfo>("api/reports/movements/users");

    public Task<ApiResult<ReverseMovementResult>> ReverseAsync(Guid id, ReverseMovementRequest request) =>
        api.SendAsync<ReverseMovementResult>(HttpMethod.Post, $"api/stock/movements/{id}/reverse", request);

    public Task<ApiResult<StockStatusList>> GetStockStatusAsync(StockReportQuery query, int skip, int take, CancellationToken cancellationToken = default) =>
        api.GetAsync<StockStatusList>(Url("api/reports/stock-status", query.Filters(), skip, take), cancellationToken);

    public Task<ApiResult<StockBalanceList>> GetStockBalancesAsync(StockReportQuery query, int skip, int take, CancellationToken cancellationToken = default) =>
        api.GetAsync<StockBalanceList>(Url("api/reports/stock-balances", query.Filters(), skip, take), cancellationToken);

    public Task<ApiResult<BinContentsReportList>> GetBinContentsAsync(StockReportQuery query, int skip, int take, CancellationToken cancellationToken = default) =>
        api.GetAsync<BinContentsReportList>(Url("api/reports/bin-contents", query.Filters(), skip, take), cancellationToken);

    public Task<ApiResult<SaleList>> GetSalesAsync(bool byProduct, SaleReportQuery query, int skip, int take, CancellationToken cancellationToken = default) =>
        api.GetAsync<SaleList>(Url(byProduct ? "api/reports/sales/by-product" : "api/reports/sales/by-customer", query.Filters(), skip, take), cancellationToken);

    public Task<ApiResult<SaleGroupList>> GetSaleGroupsAsync(SaleReportQuery query, int skip, int take, CancellationToken cancellationToken = default) =>
        api.GetAsync<SaleGroupList>(Url("api/reports/sales/groups", query.Filters(), skip, take), cancellationToken);

    public Task<ApiResult<IdleStockList>> GetIdleStockAsync(IdleStockQuery query, int skip, int take, CancellationToken cancellationToken = default) =>
        api.GetAsync<IdleStockList>(Url("api/reports/idle-stock", query.Filters(), skip, take), cancellationToken);

    public Task<ApiResult<OpenPackagingList>> GetOpenPackagingAsync(OpenPackagingQuery query, int skip, int take, CancellationToken cancellationToken = default) =>
        api.GetAsync<OpenPackagingList>(Url("api/reports/open-packaging", query.Filters(), skip, take), cancellationToken);

    public Task<ApiResult<ExpiredReservationList>> GetExpiredReservationsAsync(ExpiredReservationQuery query, int skip, int take, CancellationToken cancellationToken = default) =>
        api.GetAsync<ExpiredReservationList>(Url("api/reports/expired-reservations", query.Filters(), skip, take), cancellationToken);

    public Task<ApiResult<PurchaseSuggestionList>> GetPurchaseSuggestionAsync(PurchaseQuery query, int skip, int take, CancellationToken cancellationToken = default) =>
        api.GetAsync<PurchaseSuggestionList>(Url("api/reports/purchase-suggestion", query.Filters(), skip, take), cancellationToken);

    private static string Url(string path, string? filters, int skip, int take) =>
        filters is null ? $"{path}?skip={skip}&take={take}" : $"{path}?{filters}&skip={skip}&take={take}";
}

using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Reports;

/// <summary>The report screens' calls (issue 15): every call returns a result and never throws.</summary>
public interface IReportsClient
{
    /// <summary>The locations the reports may show to the user, with where they may post.</summary>
    Task<ApiResult<IReadOnlyList<ReportBranchInfo>>> GetBranchesAsync();

    Task<ApiResult<MovementList>> GetMovementsAsync(MovementQuery query, int skip, int take, CancellationToken cancellationToken = default);

    Task<ApiResult<MovementLineList>> GetMovementLinesAsync(MovementQuery query, int skip, int take, CancellationToken cancellationToken = default);

    Task<ApiResult<MovementDetail>> GetMovementAsync(Guid id, int skip, int take, CancellationToken cancellationToken = default);

    Task<ApiResult<IReadOnlyList<MovementUserInfo>>> GetMovementUsersAsync();

    Task<ApiResult<ReverseMovementResult>> ReverseAsync(Guid id, ReverseMovementRequest request);

    Task<ApiResult<StockStatusList>> GetStockStatusAsync(StockReportQuery query, int skip, int take, CancellationToken cancellationToken = default);

    Task<ApiResult<StockBalanceList>> GetStockBalancesAsync(StockReportQuery query, int skip, int take, CancellationToken cancellationToken = default);

    Task<ApiResult<BinContentsReportList>> GetBinContentsAsync(StockReportQuery query, int skip, int take, CancellationToken cancellationToken = default);
}

/// <summary>
/// Hareket Geçmişi's filters as the API and the Excel export read them (<see cref="Filters"/>); the screen writes the
/// same into its address (<see cref="ReportTexts.MovementAddress"/>) so a link or a reload opens the same list.
/// </summary>
public sealed record MovementQuery(
    Guid? BranchId = null,
    DateOnly? From = null,
    DateOnly? To = null,
    Guid? ProductId = null,
    Guid? BinId = null,
    DocumentKind? DocumentKind = null,
    Guid? DocumentId = null,
    string? Document = null,
    Guid? UserId = null,
    Guid? PartyId = null,
    MovementKind? Kind = null)
{
    public string? Filters() => ExcelQuery.Of(
        ("branchId", BranchId), ("from", From), ("to", To), ("productId", ProductId), ("binId", BinId), ("documentKind", DocumentKind),
        ("documentId", DocumentId), ("document", Document), ("userId", UserId), ("partyId", PartyId), ("kind", Kind));
}

/// <summary>Stok Durumu's and Raf İçeriği's filters as the API and the Excel export read them.</summary>
public sealed record StockReportQuery(
    Guid? BranchId = null,
    Guid? ProductId = null,
    string? Text = null,
    Guid? BrandId = null,
    Guid? CategoryId = null,
    bool OnlyAvailable = false,
    Guid? BinId = null,
    BinKind? BinKind = null,
    Guid? ConditionId = null,
    DateOnly? ReceiptFrom = null,
    DateOnly? ReceiptTo = null,
    bool Documentless = false,
    string? Prefix = null)
{
    public string? Filters() => ExcelQuery.Of(
        ("branchId", BranchId), ("productId", ProductId), ("q", Text), ("brandId", BrandId), ("categoryId", CategoryId),
        ("onlyAvailable", OnlyAvailable ? true : null), ("binId", BinId), ("binKind", BinKind), ("conditionId", ConditionId),
        ("receiptFrom", ReceiptFrom), ("receiptTo", ReceiptTo), ("documentless", Documentless ? true : null), ("prefix", Prefix));
}

using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Inventory;

/// <summary>
/// The stock reads of the Inventory API (issue 10) as the screens use them: where a product is and what a bin holds.
/// Kept apart from <see cref="IInventoryClient"/>, which manages bins. Every call returns a result instead of throwing.
/// </summary>
public interface IStockClient
{
    /// <summary>A product's stock at the locations the caller may see, with every balance behind the totals.</summary>
    Task<ApiResult<ProductStockDetail>> GetProductStockAsync(Guid productId);

    /// <summary>The locations whose stock the caller may see, with their code and name.</summary>
    Task<ApiResult<IReadOnlyList<StockBranchSummary>>> GetStockBranchesAsync();

    /// <summary>A page of what a bin or area holds, by internal code and then receipt date.</summary>
    Task<ApiResult<BinContents>> GetBinContentsAsync(Guid binId, int skip, int take, CancellationToken cancellationToken = default);

    /// <summary>A batch's purchase price as it stands, with its corrections (T2-01, K10); <c>Inventory.Cost.View</c>.</summary>
    Task<ApiResult<BatchCostDetail>> GetBatchCostAsync(Guid batchId);

    /// <summary>Fills or corrects a batch's purchase price per base unit; the batch and the ledger stay as they are.</summary>
    Task<ApiResult<BatchCostDetail>> SetBatchCostAsync(Guid batchId, SetBatchCostRequest request);
}

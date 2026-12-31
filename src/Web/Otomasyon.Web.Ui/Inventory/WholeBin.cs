using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Inventory;

/// <summary>What a bin holds, all of it: for a screen that offers its rows to choose from, where a row left out would read as "not here".</summary>
public static class WholeBin
{
    /// <summary>The largest page the API gives.</summary>
    public const int PageSize = 500;

    /// <summary>Reads the bin page by page; when one page cannot be read, nothing of it is.</summary>
    public static async Task<ApiResult<BinContents>> GetWholeBinAsync(this IStockClient stock, Guid binId)
    {
        var first = await stock.GetBinContentsAsync(binId, 0, PageSize);
        if (!first.Succeeded || first.Value!.Rows.Count >= first.Value.Total)
        {
            return first;
        }

        var rows = first.Value.Rows.ToList();
        for (var page = first; page.Value!.Rows.Count > 0 && rows.Count < page.Value.Total;)
        {
            page = await stock.GetBinContentsAsync(binId, rows.Count, PageSize);
            if (!page.Succeeded)
            {
                return page;
            }

            rows.AddRange(page.Value!.Rows);
        }

        // Goods taken or put between two pages move the rows: one that came twice is shown once.
        return ApiResult<BinContents>.Success(first.Value with { Rows = [.. rows.DistinctBy(r => (r.ProductId, r.BatchId, r.ConditionId, r.Document))] });
    }
}

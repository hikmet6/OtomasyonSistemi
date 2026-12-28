using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>Cards with a min and max at a location, and the calls of the replenishment endpoints (T2-07).</summary>
internal static class ReplenishmentTestData
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>What the sending location of the route could send to the receiving one.</summary>
    public static Task<ReplenishmentList> SuggestedAsync(this TransferRoute route, string? text = null, HttpClient? client = null) =>
        (client ?? route.Source.Admin).ReportAsync<ReplenishmentList>(Url(route.Source.Branch.Id, route.Target.Branch.Id, text));

    /// <summary>The row of this product, or null when it is not suggested.</summary>
    public static async Task<ReplenishmentItem?> SuggestionAsync(this TransferRoute route, Guid productId) =>
        (await route.SuggestedAsync()).Items.SingleOrDefault(i => i.ProductId == productId);

    public static string Url(Guid sourceBranchId, Guid targetBranchId, string? text = null) =>
        $"/replenishment?sourceBranchId={sourceBranchId}&targetBranchId={targetBranchId}" + (text is null ? string.Empty : "&q=" + Uri.EscapeDataString(text));

    public static Task<MinMaxList> MinMaxAsync(this HttpClient client, string query = "") => client.ReportAsync<MinMaxList>("/replenishment/levels?" + query);

    /// <summary>A card in pieces, or in metres when <paramref name="fractional"/>, with a min and max at this location.</summary>
    public static Task<ProductSummary> LeveledAsync(
        this StockWorld world, Guid branchId, decimal? min, decimal? max, bool fractional = false, TrackingType tracking = TrackingType.None, string? designation = null) =>
        world.Admin.CreateProductAsync(new SaveProductRequest(
            world.Grease.Id, null, world.Brand.Id, designation ?? "IKM-" + Guid.NewGuid().ToString("N")[..8], null, fractional ? world.Metre.Id : world.Piece.Id,
            tracking, LocationLevels: [new LocationLevel(branchId, min, max)]));

    /// <summary>Saves the card again with these levels, and passive when asked.</summary>
    public static async Task<ProductSummary> SavedAgainAsync(this StockWorld world, Guid productId, bool active, params LocationLevel[] levels)
    {
        var card = (await world.Admin.GetFromJsonAsync<ProductSummary>($"/api/products/{productId}", Ct))!;
        using var response = await world.Admin.PutAsJsonAsync($"/api/products/{productId}", new SaveProductRequest(
            card.CategoryId, card.BaseCodeId, card.BrandId, card.Designation, card.Name, card.UnitId, card.TrackingType,
            IsActive: active, LocationLevels: levels, RowVersion: card.RowVersion), Ct);
        return await PickingTestData.ReadAsync<ProductSummary>(response);
    }

    /// <summary>
    /// Copies a card <paramref name="count"/> times with its levels, straight in the database, under the internal codes
    /// <c>prefix-000001</c> and on; the new ids come back in that order.
    /// </summary>
    public static async Task<IReadOnlyList<Guid>> CopiedAsync(this StockWorld world, Guid productId, int count, string prefix)
    {
        await using var scope = world.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        db.Database.SetCommandTimeout(TimeSpan.FromMinutes(5));
        var columns = await db.Database.SqlQueryRaw<string>(
            "SELECT name AS [Value] FROM sys.columns WHERE object_id = OBJECT_ID('catalog.Products') AND is_computed = 0 AND system_type_id <> 189").ToListAsync(Ct);
        var values = columns.Select(c => c switch
        {
            "Id" => "NEWID()",
            "InternalCode" => $"CONCAT('{prefix}-', RIGHT(CONCAT('00000', n), 6))",
            "Designation" or "NormalizedDesignation" => $"CONCAT('{prefix}', n)",
            _ => $"t.[{c}]",
        });
        var sql =
            $"WITH numbers AS (SELECT TOP ({count}) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS n FROM sys.all_objects a CROSS JOIN sys.all_objects b) "
            + $"INSERT INTO catalog.Products ({string.Join(", ", columns.Select(c => $"[{c}]"))}) "
            + $"SELECT {string.Join(", ", values)} FROM catalog.Products t CROSS JOIN numbers WHERE t.Id = '{productId}'; "
            + "INSERT INTO catalog.ProductLocationLevel (ProductId, BranchId, Min, Max) SELECT p.Id, l.BranchId, l.Min, l.Max FROM catalog.Products p "
            + $"CROSS JOIN catalog.ProductLocationLevel l WHERE l.ProductId = '{productId}' AND p.InternalCode LIKE '{prefix}-%'";
        await db.Database.ExecuteSqlRawAsync(sql, Ct);
        return await db.Products.Where(p => p.InternalCode.StartsWith(prefix + "-")).OrderBy(p => p.InternalCode).Select(p => p.Id).ToListAsync(Ct);
    }
}

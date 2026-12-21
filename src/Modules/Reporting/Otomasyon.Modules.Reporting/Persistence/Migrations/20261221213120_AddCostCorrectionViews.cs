using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Reporting.Persistence.Migrations
{
    /// <summary>
    /// T2-01, K11: the reports read the purchase price that stands. A batch whose price was corrected (Inventory's
    /// <c>BatchCostCorrections</c>, append-only) shows its latest correction as <c>BatchUnitCost</c> / <c>UnitCost</c>; a
    /// purchase line (kinds 1, 2 and 16, the goods receipt) of such a batch shows that price per entered unit
    /// (<c>cost × Quantity / EnteredQuantity</c>). Sale prices are untouched; a reversal shows no price anyway. The screens
    /// and Excel queries read the same columns, so they change without a code change. Down restores the earlier views.
    /// </summary>
    public partial class AddCostCorrectionViews : Migration
    {
        private const string MovementLinesWithCorrections = """
            CREATE OR ALTER VIEW [reporting].[MovementLines] AS
            SELECT
                l.[Id] AS [LineId], l.[MovementId], l.[LineNo],
                m.[CreatedAt], m.[CreatedBy], m.[Kind], m.[Reason], m.[Note], m.[PartyId], m.[DocumentKind], m.[DocumentId],
                (SELECT d.[Code] FROM [reporting].[Documents] AS d WHERE d.[Kind] = m.[DocumentKind] AND d.[Id] = m.[DocumentId]) AS [DocumentCode],
                m.[ReversesMovementId],
                (SELECT rv.[Id] FROM [inventory].[StockMovements] AS rv WHERE rv.[ReversesMovementId] = m.[Id]) AS [ReversedByMovementId],
                l.[ProductId], l.[Quantity], l.[EnteredUnitId], l.[EnteredQuantity],
                m.[BranchId],
                l.[FromBinId], fb.[Code] AS [FromBinCode], CAST(fb.[Kind] AS tinyint) AS [FromBinKind],
                l.[FromConditionId], fc.[Name] AS [FromConditionName], fc.[IsUnspecified] AS [FromConditionUnspecified],
                l.[FromDocumentKind], l.[FromDocumentId],
                (SELECT d.[Code] FROM [reporting].[Documents] AS d WHERE d.[Kind] = l.[FromDocumentKind] AND d.[Id] = l.[FromDocumentId]) AS [FromDocumentCode],
                l.[ToBinId], tb.[Code] AS [ToBinCode], CAST(tb.[Kind] AS tinyint) AS [ToBinKind],
                l.[ToConditionId], tc.[Name] AS [ToConditionName], tc.[IsUnspecified] AS [ToConditionUnspecified],
                l.[ToDocumentKind], l.[ToDocumentId],
                (SELECT d.[Code] FROM [reporting].[Documents] AS d WHERE d.[Kind] = l.[ToDocumentKind] AND d.[Id] = l.[ToDocumentId]) AS [ToDocumentCode],
                l.[BatchId], ba.[ReceiptDate], ba.[LotNo], ba.[SupplierId],
                CASE WHEN cc.[UnitCost] IS NULL THEN ba.[UnitCost] ELSE cc.[UnitCost] END AS [BatchUnitCost],
                CASE WHEN cc.[UnitCost] IS NULL THEN ba.[CostCurrency] ELSE cc.[Currency] END AS [BatchCostCurrency],
                CASE WHEN cc.[UnitCost] IS NULL THEN ba.[CostRate] ELSE cc.[Rate] END AS [BatchCostRate],
                CASE WHEN cc.[UnitCost] IS NOT NULL AND m.[Kind] IN (1, 2, 16)
                    THEN CAST(ROUND(cc.[UnitCost] * l.[Quantity] / COALESCE(NULLIF(l.[EnteredQuantity], 0), l.[Quantity]), 4) AS decimal(18, 4))
                    ELSE l.[UnitPrice] END AS [UnitPrice],
                CASE WHEN cc.[UnitCost] IS NOT NULL AND m.[Kind] IN (1, 2, 16) THEN cc.[Currency] ELSE l.[PriceCurrency] END AS [PriceCurrency],
                CASE WHEN cc.[UnitCost] IS NOT NULL AND m.[Kind] IN (1, 2, 16) THEN cc.[Rate] ELSE l.[PriceRate] END AS [PriceRate]
            FROM [inventory].[StockMovementLines] AS l
            INNER JOIN [inventory].[StockMovements] AS m ON m.[Id] = l.[MovementId]
            LEFT JOIN [inventory].[Bins] AS fb ON fb.[Id] = l.[FromBinId]
            LEFT JOIN [inventory].[Bins] AS tb ON tb.[Id] = l.[ToBinId]
            LEFT JOIN [inventory].[StorageConditions] AS fc ON fc.[Id] = l.[FromConditionId]
            LEFT JOIN [inventory].[StorageConditions] AS tc ON tc.[Id] = l.[ToConditionId]
            LEFT JOIN [inventory].[Batches] AS ba ON ba.[Id] = l.[BatchId]
            OUTER APPLY (
                SELECT TOP (1) c.[UnitCost], c.[Currency], c.[Rate]
                FROM [inventory].[BatchCostCorrections] AS c
                WHERE c.[BatchId] = l.[BatchId]
                ORDER BY c.[Sequence] DESC) AS cc;
            """;

        private const string StockBalancesWithCorrections = """
            CREATE OR ALTER VIEW [reporting].[StockBalances] AS
            SELECT
                q.[Id] AS [QuantId], q.[ProductId],
                p.[InternalCode], p.[Designation], p.[NormalizedDesignation], p.[IsActive] AS [ProductIsActive],
                p.[BrandId], br.[Name] AS [BrandName], p.[CategoryId], ca.[Name] AS [CategoryName],
                p.[UnitId] AS [BaseUnitId], u.[Name] AS [BaseUnitName],
                q.[BranchId], q.[BinId], b.[Code] AS [BinCode], q.[BinKind], b.[SortKey],
                q.[ConditionId], c.[Name] AS [ConditionName], c.[Priority] AS [ConditionPriority], c.[IsUnspecified] AS [ConditionUnspecified],
                q.[BatchId], ba.[ReceiptDate], ba.[LotNo], ba.[SupplierId],
                CASE WHEN cc.[UnitCost] IS NULL THEN ba.[UnitCost] ELSE cc.[UnitCost] END AS [UnitCost],
                CASE WHEN cc.[UnitCost] IS NULL THEN ba.[CostCurrency] ELSE cc.[Currency] END AS [CostCurrency],
                CASE WHEN cc.[UnitCost] IS NULL THEN ba.[CostRate] ELSE cc.[Rate] END AS [CostRate],
                q.[DocumentKind], q.[DocumentId],
                (SELECT d.[Code] FROM [reporting].[Documents] AS d WHERE d.[Kind] = q.[DocumentKind] AND d.[Id] = q.[DocumentId]) AS [DocumentCode],
                q.[Quantity]
            FROM [inventory].[StockQuants] AS q
            LEFT JOIN [catalog].[Products] AS p ON p.[Id] = q.[ProductId]
            LEFT JOIN [catalog].[Brands] AS br ON br.[Id] = p.[BrandId]
            LEFT JOIN [catalog].[Categories] AS ca ON ca.[Id] = p.[CategoryId]
            LEFT JOIN [catalog].[Units] AS u ON u.[Id] = p.[UnitId]
            LEFT JOIN [inventory].[Bins] AS b ON b.[Id] = q.[BinId]
            LEFT JOIN [inventory].[StorageConditions] AS c ON c.[Id] = q.[ConditionId]
            LEFT JOIN [inventory].[Batches] AS ba ON ba.[Id] = q.[BatchId]
            OUTER APPLY (
                SELECT TOP (1) cr.[UnitCost], cr.[Currency], cr.[Rate]
                FROM [inventory].[BatchCostCorrections] AS cr
                WHERE cr.[BatchId] = q.[BatchId]
                ORDER BY cr.[Sequence] DESC) AS cc
            WHERE q.[Quantity] > 0;
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(MovementLinesWithCorrections);
            migrationBuilder.Sql(StockBalancesWithCorrections);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE OR ALTER VIEW [reporting].[MovementLines] AS
                SELECT
                    l.[Id] AS [LineId], l.[MovementId], l.[LineNo],
                    m.[CreatedAt], m.[CreatedBy], m.[Kind], m.[Reason], m.[Note], m.[PartyId], m.[DocumentKind], m.[DocumentId],
                    (SELECT d.[Code] FROM [reporting].[Documents] AS d WHERE d.[Kind] = m.[DocumentKind] AND d.[Id] = m.[DocumentId]) AS [DocumentCode],
                    m.[ReversesMovementId],
                    (SELECT rv.[Id] FROM [inventory].[StockMovements] AS rv WHERE rv.[ReversesMovementId] = m.[Id]) AS [ReversedByMovementId],
                    l.[ProductId], l.[Quantity], l.[EnteredUnitId], l.[EnteredQuantity],
                    m.[BranchId],
                    l.[FromBinId], fb.[Code] AS [FromBinCode], CAST(fb.[Kind] AS tinyint) AS [FromBinKind],
                    l.[FromConditionId], fc.[Name] AS [FromConditionName], fc.[IsUnspecified] AS [FromConditionUnspecified],
                    l.[FromDocumentKind], l.[FromDocumentId],
                    (SELECT d.[Code] FROM [reporting].[Documents] AS d WHERE d.[Kind] = l.[FromDocumentKind] AND d.[Id] = l.[FromDocumentId]) AS [FromDocumentCode],
                    l.[ToBinId], tb.[Code] AS [ToBinCode], CAST(tb.[Kind] AS tinyint) AS [ToBinKind],
                    l.[ToConditionId], tc.[Name] AS [ToConditionName], tc.[IsUnspecified] AS [ToConditionUnspecified],
                    l.[ToDocumentKind], l.[ToDocumentId],
                    (SELECT d.[Code] FROM [reporting].[Documents] AS d WHERE d.[Kind] = l.[ToDocumentKind] AND d.[Id] = l.[ToDocumentId]) AS [ToDocumentCode],
                    l.[BatchId], ba.[ReceiptDate], ba.[LotNo], ba.[SupplierId],
                    ba.[UnitCost] AS [BatchUnitCost], ba.[CostCurrency] AS [BatchCostCurrency], ba.[CostRate] AS [BatchCostRate],
                    l.[UnitPrice], l.[PriceCurrency], l.[PriceRate]
                FROM [inventory].[StockMovementLines] AS l
                INNER JOIN [inventory].[StockMovements] AS m ON m.[Id] = l.[MovementId]
                LEFT JOIN [inventory].[Bins] AS fb ON fb.[Id] = l.[FromBinId]
                LEFT JOIN [inventory].[Bins] AS tb ON tb.[Id] = l.[ToBinId]
                LEFT JOIN [inventory].[StorageConditions] AS fc ON fc.[Id] = l.[FromConditionId]
                LEFT JOIN [inventory].[StorageConditions] AS tc ON tc.[Id] = l.[ToConditionId]
                LEFT JOIN [inventory].[Batches] AS ba ON ba.[Id] = l.[BatchId];
                """);

            migrationBuilder.Sql("""
                CREATE OR ALTER VIEW [reporting].[StockBalances] AS
                SELECT
                    q.[Id] AS [QuantId], q.[ProductId],
                    p.[InternalCode], p.[Designation], p.[NormalizedDesignation], p.[IsActive] AS [ProductIsActive],
                    p.[BrandId], br.[Name] AS [BrandName], p.[CategoryId], ca.[Name] AS [CategoryName],
                    p.[UnitId] AS [BaseUnitId], u.[Name] AS [BaseUnitName],
                    q.[BranchId], q.[BinId], b.[Code] AS [BinCode], q.[BinKind], b.[SortKey],
                    q.[ConditionId], c.[Name] AS [ConditionName], c.[Priority] AS [ConditionPriority], c.[IsUnspecified] AS [ConditionUnspecified],
                    q.[BatchId], ba.[ReceiptDate], ba.[LotNo], ba.[SupplierId], ba.[UnitCost], ba.[CostCurrency], ba.[CostRate],
                    q.[DocumentKind], q.[DocumentId],
                    (SELECT d.[Code] FROM [reporting].[Documents] AS d WHERE d.[Kind] = q.[DocumentKind] AND d.[Id] = q.[DocumentId]) AS [DocumentCode],
                    q.[Quantity]
                FROM [inventory].[StockQuants] AS q
                LEFT JOIN [catalog].[Products] AS p ON p.[Id] = q.[ProductId]
                LEFT JOIN [catalog].[Brands] AS br ON br.[Id] = p.[BrandId]
                LEFT JOIN [catalog].[Categories] AS ca ON ca.[Id] = p.[CategoryId]
                LEFT JOIN [catalog].[Units] AS u ON u.[Id] = p.[UnitId]
                LEFT JOIN [inventory].[Bins] AS b ON b.[Id] = q.[BinId]
                LEFT JOIN [inventory].[StorageConditions] AS c ON c.[Id] = q.[ConditionId]
                LEFT JOIN [inventory].[Batches] AS ba ON ba.[Id] = q.[BatchId]
                WHERE q.[Quantity] > 0;
                """);
        }
    }
}

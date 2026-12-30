using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Reporting.Persistence.Migrations
{
    /// <summary>
    /// The views read the prices per base unit with their eight decimals (ADR 0018; Inventory's <c>WidenDerivedPrices</c> runs
    /// before this one). A view keeps the column types it was made with, so the two whose text stays are refreshed.
    /// </summary>
    public partial class ReadDerivedPrices : Migration
    {
        /// <summary>
        /// A corrected price is shown per the unit the line was entered in: to four decimals, which takes the rounding of the
        /// base price out again (12 × 8,33333333 is 100), and with all eight for the base unit or a part of it. The factors are
        /// cast so that the product keeps eleven decimals and no price times a factor overflows it. <c>decimal(28, 8)</c> is the
        /// most the program can read; a price per unit beyond it (10²⁰, a typing error on a unit of billions) reads as none
        /// rather than stopping every report: <c>SaleLines</c> has its amount all the same.
        /// </summary>
        private const string MovementLines = """
            CREATE OR ALTER VIEW [reporting].[MovementLines] AS
            SELECT
                l.[Id] AS [LineId], l.[MovementId], l.[LineNo],
                m.[CreatedAt], m.[CreatedBy], m.[Kind], m.[Reason], m.[Note], m.[PartyId], m.[DocumentKind], m.[DocumentId],
                (SELECT d.[Code] FROM [reporting].[Documents] AS d WHERE d.[Kind] = m.[DocumentKind] AND d.[Id] = m.[DocumentId]) AS [DocumentCode],
                m.[ReversesMovementId],
                (SELECT rv.[Id] FROM [inventory].[StockMovements] AS rv WHERE rv.[ReversesMovementId] = m.[Id]) AS [ReversedByMovementId],
                l.[ProductId], l.[Quantity],
                CASE WHEN sc.[UnitPrice] IS NOT NULL AND sc.[EnteredFactor] IS NULL AND COALESCE(l.[EnteredQuantity], 0) = 0
                    THEN NULL ELSE l.[EnteredUnitId] END AS [EnteredUnitId],
                l.[EnteredQuantity],
                m.[BranchId], m.[ToBranchId],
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
                    THEN TRY_CAST(ROUND(cc.[UnitCost] * uf.[Factor], CASE WHEN uf.[Factor] > 1 THEN 4 ELSE 8 END) AS decimal(28, 8))
                    WHEN sc.[UnitPrice] IS NOT NULL
                    THEN TRY_CAST(ROUND(sc.[UnitPrice] * uf.[Factor], CASE WHEN uf.[Factor] > 1 THEN 4 ELSE 8 END) AS decimal(28, 8))
                    ELSE l.[UnitPrice] END AS [UnitPrice],
                CASE WHEN cc.[UnitCost] IS NOT NULL AND m.[Kind] IN (1, 2, 16) THEN cc.[Currency]
                    WHEN sc.[UnitPrice] IS NOT NULL THEN sc.[Currency] ELSE l.[PriceCurrency] END AS [PriceCurrency],
                CASE WHEN cc.[UnitCost] IS NOT NULL AND m.[Kind] IN (1, 2, 16) THEN cc.[Rate]
                    WHEN sc.[UnitPrice] IS NOT NULL THEN sc.[Rate] ELSE l.[PriceRate] END AS [PriceRate]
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
                ORDER BY c.[Sequence] DESC) AS cc
            OUTER APPLY (
                SELECT TOP (1) s.[UnitPrice], s.[Currency], s.[Rate], s.[EnteredFactor]
                FROM [inventory].[SalePriceCorrections] AS s
                WHERE m.[Kind] IN (3, 13) AND s.[MovementId] = l.[MovementId] AND s.[ProductId] = l.[ProductId]
                ORDER BY s.[Sequence] DESC) AS sc
            OUTER APPLY (
                SELECT TRY_CAST(CASE
                    WHEN l.[EnteredQuantity] <> 0 THEN l.[Quantity] / l.[EnteredQuantity]
                    WHEN l.[EnteredUnitId] IS NULL OR l.[EnteredUnitId] = (SELECT p.[UnitId] FROM [catalog].[Products] AS p WHERE p.[Id] = l.[ProductId]) THEN 1
                    ELSE COALESCE(sc.[EnteredFactor], 1) END AS decimal(18, 6)) AS [Factor]) AS uf;
            """;

        private const string MovementLinesBefore = """
            CREATE OR ALTER VIEW [reporting].[MovementLines] AS
            SELECT
                l.[Id] AS [LineId], l.[MovementId], l.[LineNo],
                m.[CreatedAt], m.[CreatedBy], m.[Kind], m.[Reason], m.[Note], m.[PartyId], m.[DocumentKind], m.[DocumentId],
                (SELECT d.[Code] FROM [reporting].[Documents] AS d WHERE d.[Kind] = m.[DocumentKind] AND d.[Id] = m.[DocumentId]) AS [DocumentCode],
                m.[ReversesMovementId],
                (SELECT rv.[Id] FROM [inventory].[StockMovements] AS rv WHERE rv.[ReversesMovementId] = m.[Id]) AS [ReversedByMovementId],
                l.[ProductId], l.[Quantity],
                CASE WHEN sc.[UnitPrice] IS NOT NULL AND sc.[EnteredFactor] IS NULL AND COALESCE(l.[EnteredQuantity], 0) = 0
                    THEN NULL ELSE l.[EnteredUnitId] END AS [EnteredUnitId],
                l.[EnteredQuantity],
                m.[BranchId], m.[ToBranchId],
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
                    WHEN sc.[UnitPrice] IS NOT NULL
                    THEN CAST(ROUND(sc.[UnitPrice] * CASE
                        WHEN l.[EnteredQuantity] <> 0 THEN l.[Quantity] / l.[EnteredQuantity]
                        WHEN l.[EnteredUnitId] IS NULL OR l.[EnteredUnitId] = (SELECT p.[UnitId] FROM [catalog].[Products] AS p WHERE p.[Id] = l.[ProductId]) THEN 1
                        ELSE COALESCE(sc.[EnteredFactor], 1) END, 4) AS decimal(18, 4))
                    ELSE l.[UnitPrice] END AS [UnitPrice],
                CASE WHEN cc.[UnitCost] IS NOT NULL AND m.[Kind] IN (1, 2, 16) THEN cc.[Currency]
                    WHEN sc.[UnitPrice] IS NOT NULL THEN sc.[Currency] ELSE l.[PriceCurrency] END AS [PriceCurrency],
                CASE WHEN cc.[UnitCost] IS NOT NULL AND m.[Kind] IN (1, 2, 16) THEN cc.[Rate]
                    WHEN sc.[UnitPrice] IS NOT NULL THEN sc.[Rate] ELSE l.[PriceRate] END AS [PriceRate]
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
                ORDER BY c.[Sequence] DESC) AS cc
            OUTER APPLY (
                SELECT TOP (1) s.[UnitPrice], s.[Currency], s.[Rate], s.[EnteredFactor]
                FROM [inventory].[SalePriceCorrections] AS s
                WHERE m.[Kind] IN (3, 13) AND s.[MovementId] = l.[MovementId] AND s.[ProductId] = l.[ProductId]
                ORDER BY s.[Sequence] DESC) AS sc;
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(MovementLines);
            migrationBuilder.Sql("EXEC sys.sp_refreshview N'[reporting].[SaleLines]';");
            migrationBuilder.Sql("EXEC sys.sp_refreshview N'[reporting].[StockBalances]';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(MovementLinesBefore);
        }
    }
}

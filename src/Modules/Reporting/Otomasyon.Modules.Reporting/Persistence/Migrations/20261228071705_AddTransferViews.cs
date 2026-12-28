using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Reporting.Persistence.Migrations
{
    /// <summary>
    /// T2-06: a transfer taken over is a movement at two locations, so <c>Movements</c> and <c>MovementLines</c> carry the
    /// second one (<c>ToBranchId</c>, null for every other movement), and <c>Documents</c> names a transfer by its <c>TR-</c>
    /// code (kind 3). The rest of the views is as <c>ReadMovementBranch</c>, <c>AddSalePriceViews</c> and
    /// <c>AddCustomerOrderViews</c> left them, and Down restores those.
    /// </summary>
    public partial class AddTransferViews : Migration
    {
        private const string Documents = """
            CREATE OR ALTER VIEW [reporting].[Documents] AS
            SELECT r.[DocumentKind] AS [Kind], r.[Id], r.[Code] FROM [inventory].[Reservations] AS r
            UNION ALL
            SELECT CAST(3 AS tinyint) AS [Kind], t.[Id], t.[Code] FROM [inventory].[Transfers] AS t
            UNION ALL
            SELECT CAST(4 AS tinyint) AS [Kind], g.[Id], g.[Code] FROM [inventory].[GoodsReceipts] AS g
            UNION ALL
            SELECT CAST(5 AS tinyint) AS [Kind], c.[Id], c.[Code] FROM [inventory].[CountSessions] AS c
            UNION ALL
            SELECT CAST(7 AS tinyint) AS [Kind], p.[Id], p.[Code] FROM [inventory].[PutawayLists] AS p;
            """;

        private const string Movements = """
            CREATE OR ALTER VIEW [reporting].[Movements] AS
            SELECT
                m.[Id] AS [MovementId], m.[CompanyId], m.[CreatedAt], m.[CreatedBy], m.[Kind], m.[Reason], m.[Note], m.[PartyId],
                m.[DocumentKind], m.[DocumentId],
                (SELECT d.[Code] FROM [reporting].[Documents] AS d WHERE d.[Kind] = m.[DocumentKind] AND d.[Id] = m.[DocumentId]) AS [DocumentCode],
                m.[ReversesMovementId],
                (SELECT rv.[Id] FROM [inventory].[StockMovements] AS rv WHERE rv.[ReversesMovementId] = m.[Id]) AS [ReversedByMovementId],
                (SELECT COUNT(*) FROM [inventory].[StockMovementLines] AS l WHERE l.[MovementId] = m.[Id]) AS [LineCount],
                m.[BranchId], m.[ToBranchId]
            FROM [inventory].[StockMovements] AS m;
            """;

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

        private const string DocumentsBefore = """
            CREATE OR ALTER VIEW [reporting].[Documents] AS
            SELECT r.[DocumentKind] AS [Kind], r.[Id], r.[Code] FROM [inventory].[Reservations] AS r
            UNION ALL
            SELECT CAST(4 AS tinyint) AS [Kind], g.[Id], g.[Code] FROM [inventory].[GoodsReceipts] AS g
            UNION ALL
            SELECT CAST(5 AS tinyint) AS [Kind], c.[Id], c.[Code] FROM [inventory].[CountSessions] AS c
            UNION ALL
            SELECT CAST(7 AS tinyint) AS [Kind], p.[Id], p.[Code] FROM [inventory].[PutawayLists] AS p;
            """;

        private const string MovementsBefore = """
            CREATE OR ALTER VIEW [reporting].[Movements] AS
            SELECT
                m.[Id] AS [MovementId], m.[CompanyId], m.[CreatedAt], m.[CreatedBy], m.[Kind], m.[Reason], m.[Note], m.[PartyId],
                m.[DocumentKind], m.[DocumentId],
                (SELECT d.[Code] FROM [reporting].[Documents] AS d WHERE d.[Kind] = m.[DocumentKind] AND d.[Id] = m.[DocumentId]) AS [DocumentCode],
                m.[ReversesMovementId],
                (SELECT rv.[Id] FROM [inventory].[StockMovements] AS rv WHERE rv.[ReversesMovementId] = m.[Id]) AS [ReversedByMovementId],
                (SELECT COUNT(*) FROM [inventory].[StockMovementLines] AS l WHERE l.[MovementId] = m.[Id]) AS [LineCount],
                m.[BranchId]
            FROM [inventory].[StockMovements] AS m;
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
            migrationBuilder.Sql(Documents);
            migrationBuilder.Sql(Movements);
            migrationBuilder.Sql(MovementLines);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(MovementLinesBefore);
            migrationBuilder.Sql(MovementsBefore);
            migrationBuilder.Sql(DocumentsBefore);
        }
    }
}

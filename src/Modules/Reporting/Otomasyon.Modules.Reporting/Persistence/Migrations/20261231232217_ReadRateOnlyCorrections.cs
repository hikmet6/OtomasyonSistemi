using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Reporting.Persistence.Migrations
{
    /// <summary>
    /// The views tell a correction of a sale price from an exchange rate written alone (ADR 0018; Inventory's <c>RateOnlyCorrections</c>
    /// runs before this one). The rate changes neither the price nor the amount of a line.
    /// </summary>
    public partial class ReadRateOnlyCorrections : Migration
    {
        /// <summary>
        /// As before, with the rate that stands: the last one written alone for the currency of the line's price since that price was.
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
                    WHEN sr.[Currency] IS NOT NULL THEN sr.[Rate]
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
                SELECT TOP (1) s.[UnitPrice], s.[Currency], s.[Rate], s.[EnteredFactor], s.[Sequence]
                FROM [inventory].[SalePriceCorrections] AS s
                WHERE m.[Kind] IN (3, 13) AND s.[MovementId] = l.[MovementId] AND s.[ProductId] = l.[ProductId] AND s.[RateOnly] = 0
                ORDER BY s.[Sequence] DESC) AS sc
            OUTER APPLY (
                SELECT TOP (1) s.[Currency], s.[Rate]
                FROM [inventory].[SalePriceCorrections] AS s
                WHERE m.[Kind] IN (3, 13) AND s.[MovementId] = l.[MovementId] AND s.[ProductId] = l.[ProductId] AND s.[RateOnly] = 1
                    AND s.[Currency] = CASE WHEN sc.[UnitPrice] IS NOT NULL THEN sc.[Currency] ELSE l.[PriceCurrency] END
                    AND s.[Sequence] > COALESCE(sc.[Sequence], 0)
                ORDER BY s.[Sequence] DESC) AS sr
            OUTER APPLY (
                SELECT TRY_CAST(CASE
                    WHEN l.[EnteredQuantity] <> 0 THEN l.[Quantity] / l.[EnteredQuantity]
                    WHEN l.[EnteredUnitId] IS NULL OR l.[EnteredUnitId] = (SELECT p.[UnitId] FROM [catalog].[Products] AS p WHERE p.[Id] = l.[ProductId]) THEN 1
                    ELSE COALESCE(sc.[EnteredFactor], 1) END AS decimal(18, 6)) AS [Factor]) AS uf;
            """;

        /// <summary>As before, by the corrections that write a price; an amount does not depend on a rate.</summary>
        private const string SaleLines = """
            CREATE OR ALTER VIEW [reporting].[SaleLines] AS
            SELECT
                x.[LineId], x.[MovementId], x.[CreatedAt], x.[BranchId], x.[PartyId], x.[ProductId], x.[Quantity], x.[Amount],
                CASE WHEN x.[Amount] IS NULL THEN NULL ELSE COALESCE(NULLIF(x.[PriceCurrency], ''), 'TRY') END AS [Currency],
                x.[InternalCode], x.[Designation], x.[NormalizedDesignation], x.[ProductIsActive], x.[BrandId], x.[BrandName], x.[CategoryId],
                x.[BaseUnitId], x.[BaseUnitName], x.[ParseStatus], x.[EquivalenceKey], x.[EquivalenceRootCategoryId], x.[EquivalenceRootCategoryName], x.[EquivalenceGroupId]
            FROM (
                SELECT
                    l.[Id] AS [LineId], l.[MovementId], m.[CreatedAt], m.[BranchId], m.[PartyId], l.[ProductId], l.[Quantity],
                    CASE WHEN sc.[UnitPrice] IS NOT NULL THEN sc.[Currency] ELSE l.[PriceCurrency] END AS [PriceCurrency],
                    CASE
                        WHEN sc.[UnitPrice] IS NOT NULL
                            THEN CAST(ROUND(sc.[UnitPrice] * l.[Quantity], 4) AS decimal(28, 4))
                        WHEN l.[EnteredUnitId] IS NULL OR l.[EnteredUnitId] = p.[UnitId]
                            THEN CAST(ROUND(l.[UnitPrice] * l.[Quantity], 4) AS decimal(28, 4))
                        WHEN COALESCE(l.[EnteredQuantity], 0) <> 0
                            THEN CAST(ROUND(l.[UnitPrice] * l.[EnteredQuantity], 4) AS decimal(28, 4))
                        ELSE CAST(ROUND(CAST(l.[UnitPrice] * l.[Quantity] AS decimal(28, 7)) / NULLIF(u.[Factor], 0), 4) AS decimal(28, 4))
                    END AS [Amount],
                    p.[InternalCode], p.[Designation], p.[NormalizedDesignation], p.[IsActive] AS [ProductIsActive],
                    p.[BrandId], br.[Name] AS [BrandName], p.[CategoryId], p.[UnitId] AS [BaseUnitId], un.[Name] AS [BaseUnitName],
                    p.[ParseStatus], p.[EquivalenceKey], p.[EquivalenceRootCategoryId], rc.[Name] AS [EquivalenceRootCategoryName], p.[EquivalenceGroupId]
                FROM [inventory].[StockMovements] AS m
                INNER JOIN [inventory].[StockMovementLines] AS l ON l.[MovementId] = m.[Id]
                INNER JOIN [catalog].[Products] AS p ON p.[Id] = l.[ProductId]
                LEFT JOIN [catalog].[Brands] AS br ON br.[Id] = p.[BrandId]
                LEFT JOIN [catalog].[Units] AS un ON un.[Id] = p.[UnitId]
                LEFT JOIN [catalog].[Categories] AS rc ON rc.[Id] = p.[EquivalenceRootCategoryId]
                LEFT JOIN [catalog].[ProductUnitLink] AS u ON u.[ProductId] = l.[ProductId] AND u.[UnitId] = l.[EnteredUnitId]
                OUTER APPLY (
                    SELECT TOP (1) s.[UnitPrice], s.[Currency]
                    FROM [inventory].[SalePriceCorrections] AS s
                    WHERE s.[MovementId] = l.[MovementId] AND s.[ProductId] = l.[ProductId] AND s.[RateOnly] = 0
                    ORDER BY s.[Sequence] DESC) AS sc
                WHERE m.[Kind] IN (3, 13)
                    AND NOT EXISTS (SELECT 1 FROM [inventory].[StockMovements] AS rv WHERE rv.[ReversesMovementId] = m.[Id])) AS x;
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

        private const string SaleLinesBefore = """
            CREATE OR ALTER VIEW [reporting].[SaleLines] AS
            SELECT
                x.[LineId], x.[MovementId], x.[CreatedAt], x.[BranchId], x.[PartyId], x.[ProductId], x.[Quantity], x.[Amount],
                CASE WHEN x.[Amount] IS NULL THEN NULL ELSE COALESCE(NULLIF(x.[PriceCurrency], ''), 'TRY') END AS [Currency],
                x.[InternalCode], x.[Designation], x.[NormalizedDesignation], x.[ProductIsActive], x.[BrandId], x.[BrandName], x.[CategoryId],
                x.[BaseUnitId], x.[BaseUnitName], x.[ParseStatus], x.[EquivalenceKey], x.[EquivalenceRootCategoryId], x.[EquivalenceRootCategoryName], x.[EquivalenceGroupId]
            FROM (
                SELECT
                    l.[Id] AS [LineId], l.[MovementId], m.[CreatedAt], m.[BranchId], m.[PartyId], l.[ProductId], l.[Quantity],
                    CASE WHEN sc.[UnitPrice] IS NOT NULL THEN sc.[Currency] ELSE l.[PriceCurrency] END AS [PriceCurrency],
                    CASE
                        WHEN sc.[UnitPrice] IS NOT NULL
                            THEN CAST(ROUND(sc.[UnitPrice] * l.[Quantity], 4) AS decimal(28, 4))
                        WHEN l.[EnteredUnitId] IS NULL OR l.[EnteredUnitId] = p.[UnitId]
                            THEN CAST(ROUND(l.[UnitPrice] * l.[Quantity], 4) AS decimal(28, 4))
                        WHEN COALESCE(l.[EnteredQuantity], 0) <> 0
                            THEN CAST(ROUND(l.[UnitPrice] * l.[EnteredQuantity], 4) AS decimal(28, 4))
                        ELSE CAST(ROUND(CAST(l.[UnitPrice] * l.[Quantity] AS decimal(28, 7)) / NULLIF(u.[Factor], 0), 4) AS decimal(28, 4))
                    END AS [Amount],
                    p.[InternalCode], p.[Designation], p.[NormalizedDesignation], p.[IsActive] AS [ProductIsActive],
                    p.[BrandId], br.[Name] AS [BrandName], p.[CategoryId], p.[UnitId] AS [BaseUnitId], un.[Name] AS [BaseUnitName],
                    p.[ParseStatus], p.[EquivalenceKey], p.[EquivalenceRootCategoryId], rc.[Name] AS [EquivalenceRootCategoryName], p.[EquivalenceGroupId]
                FROM [inventory].[StockMovements] AS m
                INNER JOIN [inventory].[StockMovementLines] AS l ON l.[MovementId] = m.[Id]
                INNER JOIN [catalog].[Products] AS p ON p.[Id] = l.[ProductId]
                LEFT JOIN [catalog].[Brands] AS br ON br.[Id] = p.[BrandId]
                LEFT JOIN [catalog].[Units] AS un ON un.[Id] = p.[UnitId]
                LEFT JOIN [catalog].[Categories] AS rc ON rc.[Id] = p.[EquivalenceRootCategoryId]
                LEFT JOIN [catalog].[ProductUnitLink] AS u ON u.[ProductId] = l.[ProductId] AND u.[UnitId] = l.[EnteredUnitId]
                OUTER APPLY (
                    SELECT TOP (1) s.[UnitPrice], s.[Currency]
                    FROM [inventory].[SalePriceCorrections] AS s
                    WHERE s.[MovementId] = l.[MovementId] AND s.[ProductId] = l.[ProductId]
                    ORDER BY s.[Sequence] DESC) AS sc
                WHERE m.[Kind] IN (3, 13)
                    AND NOT EXISTS (SELECT 1 FROM [inventory].[StockMovements] AS rv WHERE rv.[ReversesMovementId] = m.[Id])) AS x;
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(MovementLines);
            migrationBuilder.Sql(SaleLines);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(SaleLinesBefore);
            migrationBuilder.Sql(MovementLinesBefore);
        }
    }
}

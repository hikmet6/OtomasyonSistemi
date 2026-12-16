using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Reporting.Persistence.Migrations
{
    /// <summary>
    /// The read-only views of issue 15 (ADR 0013). They read the Inventory and Catalog tables and write nothing; names of
    /// users, parties and locations are not here (they come through the modules' contracts). Joins go by primary key and
    /// codes come from scalar subqueries, so a query that does not use a column does not pay for it. The balance filter
    /// stays the literal <c>[Quantity] &gt; 0</c>: the filtered indexes of the balances match constants only.
    /// </summary>
    public partial class AddReportingViews : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE OR ALTER VIEW [reporting].[Documents] AS
                SELECT CAST(1 AS tinyint) AS [Kind], r.[Id], r.[Code] FROM [inventory].[Reservations] AS r
                UNION ALL
                SELECT CAST(5 AS tinyint) AS [Kind], c.[Id], c.[Code] FROM [inventory].[CountSessions] AS c;
                """);

            migrationBuilder.Sql("""
                CREATE OR ALTER VIEW [reporting].[Movements] AS
                SELECT
                    m.[Id] AS [MovementId], m.[CompanyId], m.[CreatedAt], m.[CreatedBy], m.[Kind], m.[Reason], m.[Note], m.[PartyId],
                    m.[DocumentKind], m.[DocumentId],
                    (SELECT d.[Code] FROM [reporting].[Documents] AS d WHERE d.[Kind] = m.[DocumentKind] AND d.[Id] = m.[DocumentId]) AS [DocumentCode],
                    m.[ReversesMovementId],
                    (SELECT rv.[Id] FROM [inventory].[StockMovements] AS rv WHERE rv.[ReversesMovementId] = m.[Id]) AS [ReversedByMovementId],
                    (SELECT COUNT(*) FROM [inventory].[StockMovementLines] AS l WHERE l.[MovementId] = m.[Id]) AS [LineCount],
                    (SELECT COALESCE(tb.[BranchId], fb.[BranchId])
                        FROM [inventory].[StockMovementLines] AS l
                        LEFT JOIN [inventory].[Bins] AS tb ON tb.[Id] = l.[ToBinId]
                        LEFT JOIN [inventory].[Bins] AS fb ON fb.[Id] = l.[FromBinId]
                        WHERE l.[MovementId] = m.[Id] AND l.[LineNo] = 1) AS [BranchId]
                FROM [inventory].[StockMovements] AS m;
                """);

            migrationBuilder.Sql("""
                CREATE OR ALTER VIEW [reporting].[MovementLines] AS
                SELECT
                    l.[Id] AS [LineId], l.[MovementId], l.[LineNo],
                    m.[CreatedAt], m.[CreatedBy], m.[Kind], m.[Reason], m.[Note], m.[PartyId], m.[DocumentKind], m.[DocumentId],
                    (SELECT d.[Code] FROM [reporting].[Documents] AS d WHERE d.[Kind] = m.[DocumentKind] AND d.[Id] = m.[DocumentId]) AS [DocumentCode],
                    m.[ReversesMovementId],
                    (SELECT rv.[Id] FROM [inventory].[StockMovements] AS rv WHERE rv.[ReversesMovementId] = m.[Id]) AS [ReversedByMovementId],
                    l.[ProductId], l.[Quantity], l.[EnteredUnitId], l.[EnteredQuantity],
                    COALESCE(tb.[BranchId], fb.[BranchId]) AS [BranchId],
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

            migrationBuilder.Sql("""
                CREATE OR ALTER VIEW [reporting].[CategoryTree] AS
                WITH [Tree] AS (
                    SELECT c.[Id] AS [RootId], c.[Id] AS [DescendantId] FROM [catalog].[Categories] AS c
                    UNION ALL
                    SELECT t.[RootId], c.[Id] FROM [Tree] AS t INNER JOIN [catalog].[Categories] AS c ON c.[ParentId] = t.[DescendantId]
                )
                SELECT [RootId], [DescendantId] FROM [Tree];
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP VIEW IF EXISTS [reporting].[CategoryTree];");
            migrationBuilder.Sql("DROP VIEW IF EXISTS [reporting].[StockBalances];");
            migrationBuilder.Sql("DROP VIEW IF EXISTS [reporting].[MovementLines];");
            migrationBuilder.Sql("DROP VIEW IF EXISTS [reporting].[Movements];");
            migrationBuilder.Sql("DROP VIEW IF EXISTS [reporting].[Documents];");
        }
    }
}

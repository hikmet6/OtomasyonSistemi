using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Reporting.Persistence.Migrations
{
    /// <summary>
    /// The movements' location is the movement's own column now (Inventory's <c>AddMovementBranch</c>; review 15, I-2):
    /// <c>Movements.BranchId</c> and <c>MovementLines.BranchId</c> read <c>StockMovements.BranchId</c>, which its index
    /// seeks, instead of working it out from the first line's bins on every row. A movement is at one location, so a line's
    /// location is its movement's. Down restores the computed columns.
    /// </summary>
    public partial class ReadMovementBranch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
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
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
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
        }
    }
}

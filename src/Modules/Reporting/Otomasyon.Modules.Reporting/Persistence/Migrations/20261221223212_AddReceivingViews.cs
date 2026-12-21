using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Reporting.Persistence.Migrations
{
    /// <summary>
    /// T2-01: the goods receipts in the reports. <c>Documents</c> names a receipt by its <c>MK-</c> code (kind 4), so the
    /// movement history and the balances show it; the new <c>PendingReceipts</c> (K12) sums, per location and card, the
    /// goods on receipts waiting for their control (a counted line's sound and damaged goods, else its document quantity)
    /// for Stok Durumu's "Kontrolde" column, with the card's names for its filters. Down restores the earlier
    /// <c>Documents</c> and drops <c>PendingReceipts</c>.
    /// </summary>
    public partial class AddReceivingViews : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE OR ALTER VIEW [reporting].[Documents] AS
                SELECT CAST(1 AS tinyint) AS [Kind], r.[Id], r.[Code] FROM [inventory].[Reservations] AS r
                UNION ALL
                SELECT CAST(4 AS tinyint) AS [Kind], g.[Id], g.[Code] FROM [inventory].[GoodsReceipts] AS g
                UNION ALL
                SELECT CAST(5 AS tinyint) AS [Kind], c.[Id], c.[Code] FROM [inventory].[CountSessions] AS c;
                """);

            migrationBuilder.Sql("""
                CREATE OR ALTER VIEW [reporting].[PendingReceipts] AS
                SELECT
                    r.[BranchId], l.[ProductId],
                    p.[InternalCode], p.[Designation], p.[NormalizedDesignation],
                    p.[BrandId], br.[Name] AS [BrandName], p.[CategoryId], ca.[Name] AS [CategoryName], u.[Name] AS [BaseUnitName],
                    CAST(SUM(CASE WHEN l.[CountedSound] IS NOT NULL AND l.[CountedDamaged] IS NOT NULL
                        THEN l.[CountedSound] + l.[CountedDamaged] ELSE l.[DocumentQuantity] END) AS decimal(18, 3)) AS [Quantity]
                FROM [inventory].[GoodsReceiptLines] AS l
                INNER JOIN [inventory].[GoodsReceipts] AS r ON r.[Id] = l.[ReceiptId]
                LEFT JOIN [catalog].[Products] AS p ON p.[Id] = l.[ProductId]
                LEFT JOIN [catalog].[Brands] AS br ON br.[Id] = p.[BrandId]
                LEFT JOIN [catalog].[Categories] AS ca ON ca.[Id] = p.[CategoryId]
                LEFT JOIN [catalog].[Units] AS u ON u.[Id] = p.[UnitId]
                WHERE r.[Status] = 1
                GROUP BY r.[BranchId], l.[ProductId], p.[InternalCode], p.[Designation], p.[NormalizedDesignation],
                    p.[BrandId], br.[Name], p.[CategoryId], ca.[Name], u.[Name]
                HAVING SUM(CASE WHEN l.[CountedSound] IS NOT NULL AND l.[CountedDamaged] IS NOT NULL
                    THEN l.[CountedSound] + l.[CountedDamaged] ELSE l.[DocumentQuantity] END) > 0;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP VIEW IF EXISTS [reporting].[PendingReceipts];");

            migrationBuilder.Sql("""
                CREATE OR ALTER VIEW [reporting].[Documents] AS
                SELECT CAST(1 AS tinyint) AS [Kind], r.[Id], r.[Code] FROM [inventory].[Reservations] AS r
                UNION ALL
                SELECT CAST(5 AS tinyint) AS [Kind], c.[Id], c.[Code] FROM [inventory].[CountSessions] AS c;
                """);
        }
    }
}

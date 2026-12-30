using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Reporting.Persistence.Migrations
{
    /// <summary>
    /// T2-11: three views for the sales reports and the reports beside them. <c>SaleLines</c> is the ledger lines that count
    /// as sales (Satış 3, Teslim 13; S23) with their card, without the sales that were undone; <c>Reservations</c> the Ayırma documents; <c>Conditions</c> the storage conditions. No table is touched.
    /// </summary>
    public partial class AddSalesReportViews : Migration
    {
        /// <summary>
        /// The line's money at the price that stands. The latest correction is per base unit, so it is multiplied by the base
        /// quantity: <c>MovementLines</c> shows it per entered unit, rounded, and that times many small units is another sum. A
        /// price that was not corrected is per entered unit. A line split over balances names its unit but not how many of it
        /// when that has more than three decimals, so its share is worked out from the unit's factor (which a card with movements
        /// cannot change). The product is formed before the division, so the quotient keeps eleven decimals and the rounding to
        /// four is of the exact figure. <c>decimal(28, 4)</c> holds the largest price, also one corrected per a small unit, times the
        /// largest quantity the ledger takes: one absurd entry must not stop the report of everything else.
        /// The lines are read from the ledger and not from <c>MovementLines</c>, which works out much that a sale does not need.
        /// </summary>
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
                    WHERE s.[MovementId] = l.[MovementId] AND s.[ProductId] = l.[ProductId]
                    ORDER BY s.[Sequence] DESC) AS sc
                WHERE m.[Kind] IN (3, 13)
                    AND NOT EXISTS (SELECT 1 FROM [inventory].[StockMovements] AS rv WHERE rv.[ReversesMovementId] = m.[Id])) AS x;
            """;

        private const string Reservations = """
            CREATE OR ALTER VIEW [reporting].[Reservations] AS
            SELECT r.[Id], r.[Code], r.[DocumentKind], r.[BranchId], r.[PartyId], r.[ExpiresAt]
            FROM [inventory].[Reservations] AS r
            WHERE r.[Type] = 1;
            """;

        private const string Conditions = """
            CREATE OR ALTER VIEW [reporting].[Conditions] AS
            SELECT c.[Id], c.[Name], c.[Priority], c.[IsDefault], c.[IsUnspecified]
            FROM [inventory].[StorageConditions] AS c;
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(SaleLines);
            migrationBuilder.Sql(Reservations);
            migrationBuilder.Sql(Conditions);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP VIEW IF EXISTS [reporting].[Conditions];");
            migrationBuilder.Sql("DROP VIEW IF EXISTS [reporting].[Reservations];");
            migrationBuilder.Sql("DROP VIEW IF EXISTS [reporting].[SaleLines];");
        }
    }
}

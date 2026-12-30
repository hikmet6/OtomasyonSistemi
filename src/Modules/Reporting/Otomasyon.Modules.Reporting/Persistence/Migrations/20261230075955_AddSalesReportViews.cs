using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Reporting.Persistence.Migrations
{
    /// <summary>
    /// T2-11: three views for the sales reports and the reports beside them. <c>SaleLines</c> is the lines of
    /// <c>MovementLines</c> that count as sales (Satış 3, Teslim 13; S23) with their card, without the sales that were undone;
    /// <c>Reservations</c> the Ayırma documents; <c>Conditions</c> the storage conditions. No table is touched.
    /// </summary>
    public partial class AddSalesReportViews : Migration
    {
        /// <summary>
        /// The line's money: the price is per entered unit, the quantity in base units. A line split over balances names its
        /// unit but not how many of it when that has more than three decimals, so its share is worked out from the unit's factor
        /// (which a card with movements cannot change). The product is formed before the division, so the quotient keeps
        /// eleven decimals and the rounding to four is of the exact figure. <c>decimal(23, 4)</c> holds the largest price times the
        /// largest quantity the ledger takes: one absurd entry must not stop the report of everything else.
        /// </summary>
        private const string SaleLines = """
            CREATE OR ALTER VIEW [reporting].[SaleLines] AS
            SELECT
                x.[LineId], x.[MovementId], x.[CreatedAt], x.[BranchId], x.[PartyId], x.[ProductId], x.[Quantity], x.[Amount],
                CASE WHEN x.[Amount] IS NULL THEN NULL ELSE COALESCE(NULLIF(x.[PriceCurrency], ''), 'TRY') END AS [Currency],
                x.[InternalCode], x.[Designation], x.[NormalizedDesignation], x.[ProductIsActive], x.[BrandId], x.[BrandName], x.[CategoryId],
                x.[BaseUnitId], x.[BaseUnitName], x.[ParseStatus], x.[EquivalenceKey], x.[EquivalenceRootCategoryId], x.[EquivalenceGroupId]
            FROM (
                SELECT
                    l.[LineId], l.[MovementId], l.[CreatedAt], l.[BranchId], l.[PartyId], l.[ProductId], l.[Quantity], l.[PriceCurrency],
                    CASE
                        WHEN l.[EnteredUnitId] IS NULL OR l.[EnteredUnitId] = p.[UnitId]
                            THEN CAST(ROUND(l.[UnitPrice] * l.[Quantity], 4) AS decimal(23, 4))
                        WHEN COALESCE(l.[EnteredQuantity], 0) <> 0
                            THEN CAST(ROUND(l.[UnitPrice] * l.[EnteredQuantity], 4) AS decimal(23, 4))
                        ELSE CAST(ROUND(CAST(l.[UnitPrice] * l.[Quantity] AS decimal(28, 7)) / NULLIF(u.[Factor], 0), 4) AS decimal(23, 4))
                    END AS [Amount],
                    p.[InternalCode], p.[Designation], p.[NormalizedDesignation], p.[IsActive] AS [ProductIsActive],
                    p.[BrandId], br.[Name] AS [BrandName], p.[CategoryId], p.[UnitId] AS [BaseUnitId], un.[Name] AS [BaseUnitName],
                    p.[ParseStatus], p.[EquivalenceKey], p.[EquivalenceRootCategoryId], p.[EquivalenceGroupId]
                FROM [reporting].[MovementLines] AS l
                INNER JOIN [catalog].[Products] AS p ON p.[Id] = l.[ProductId]
                LEFT JOIN [catalog].[Brands] AS br ON br.[Id] = p.[BrandId]
                LEFT JOIN [catalog].[Units] AS un ON un.[Id] = p.[UnitId]
                LEFT JOIN [catalog].[ProductUnitLink] AS u ON u.[ProductId] = l.[ProductId] AND u.[UnitId] = l.[EnteredUnitId]
                WHERE l.[Kind] IN (3, 13) AND l.[ReversedByMovementId] IS NULL) AS x;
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

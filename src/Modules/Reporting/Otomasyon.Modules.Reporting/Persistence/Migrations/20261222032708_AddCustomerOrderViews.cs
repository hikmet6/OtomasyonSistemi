using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Reporting.Persistence.Migrations
{
    /// <summary>
    /// T2-03: <c>Documents</c> names a customer order by the kind its ledger rows carry, so the reservations from before
    /// keep kind 1 and every later order has kind 2; <c>Allocations</c> is what the open orders hold of a product in a
    /// location. Down restores T2-02's <c>Documents</c>.
    /// </summary>
    public partial class AddCustomerOrderViews : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE OR ALTER VIEW [reporting].[Documents] AS
                SELECT r.[DocumentKind] AS [Kind], r.[Id], r.[Code] FROM [inventory].[Reservations] AS r
                UNION ALL
                SELECT CAST(4 AS tinyint) AS [Kind], g.[Id], g.[Code] FROM [inventory].[GoodsReceipts] AS g
                UNION ALL
                SELECT CAST(5 AS tinyint) AS [Kind], c.[Id], c.[Code] FROM [inventory].[CountSessions] AS c
                UNION ALL
                SELECT CAST(7 AS tinyint) AS [Kind], p.[Id], p.[Code] FROM [inventory].[PutawayLists] AS p;
                """);

            migrationBuilder.Sql("""
                CREATE OR ALTER VIEW [reporting].[Allocations] AS
                SELECT a.[ProductId], a.[BranchId], a.[Quantity] FROM [inventory].[ProductAllocations] AS a WHERE a.[Quantity] > 0;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP VIEW IF EXISTS [reporting].[Allocations];");

            migrationBuilder.Sql("""
                CREATE OR ALTER VIEW [reporting].[Documents] AS
                SELECT CAST(1 AS tinyint) AS [Kind], r.[Id], r.[Code] FROM [inventory].[Reservations] AS r
                UNION ALL
                SELECT CAST(4 AS tinyint) AS [Kind], g.[Id], g.[Code] FROM [inventory].[GoodsReceipts] AS g
                UNION ALL
                SELECT CAST(5 AS tinyint) AS [Kind], c.[Id], c.[Code] FROM [inventory].[CountSessions] AS c
                UNION ALL
                SELECT CAST(7 AS tinyint) AS [Kind], p.[Id], p.[Code] FROM [inventory].[PutawayLists] AS p;
                """);
        }
    }
}

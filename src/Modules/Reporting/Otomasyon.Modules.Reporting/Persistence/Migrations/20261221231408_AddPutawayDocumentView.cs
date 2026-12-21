using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Reporting.Persistence.Migrations
{
    /// <summary>
    /// T2-02: <c>Documents</c> names a putaway list by its <c>RL-</c> code (kind 7), so the movement history shows the
    /// shelving movements under their list and finds them by its code. Down restores T2-01's <c>Documents</c>.
    /// </summary>
    public partial class AddPutawayDocumentView : Migration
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
                SELECT CAST(5 AS tinyint) AS [Kind], c.[Id], c.[Code] FROM [inventory].[CountSessions] AS c
                UNION ALL
                SELECT CAST(7 AS tinyint) AS [Kind], p.[Id], p.[Code] FROM [inventory].[PutawayLists] AS p;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE OR ALTER VIEW [reporting].[Documents] AS
                SELECT CAST(1 AS tinyint) AS [Kind], r.[Id], r.[Code] FROM [inventory].[Reservations] AS r
                UNION ALL
                SELECT CAST(4 AS tinyint) AS [Kind], g.[Id], g.[Code] FROM [inventory].[GoodsReceipts] AS g
                UNION ALL
                SELECT CAST(5 AS tinyint) AS [Kind], c.[Id], c.[Code] FROM [inventory].[CountSessions] AS c;
                """);
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Reporting.Persistence.Migrations
{
    /// <summary>
    /// T2-12: two views for Alım Önerisi. <c>Cards</c> is every stock card with what puts it in a bucket of equivalents, sold or
    /// not (<c>SaleLines</c> knows only the sold ones); <c>Categories</c> the tree with the target months. No table is touched.
    /// </summary>
    public partial class AddPurchaseSuggestionViews : Migration
    {
        /// <summary>The names are outer joins on primary keys, so a read that does not ask for them does not pay for them.</summary>
        private const string Cards = """
            CREATE OR ALTER VIEW [reporting].[Cards] AS
            SELECT
                p.[Id] AS [ProductId], p.[InternalCode], p.[Designation], p.[NormalizedDesignation], p.[IsActive],
                br.[Name] AS [BrandName], p.[CategoryId], p.[UnitId] AS [BaseUnitId], un.[Name] AS [BaseUnitName],
                COALESCE(un.[AllowsFraction], CAST(0 AS bit)) AS [AllowsFraction],
                p.[ParseStatus], p.[EquivalenceKey], p.[EquivalenceRootCategoryId], rc.[Name] AS [EquivalenceRootCategoryName], p.[EquivalenceGroupId]
            FROM [catalog].[Products] AS p
            LEFT JOIN [catalog].[Brands] AS br ON br.[Id] = p.[BrandId]
            LEFT JOIN [catalog].[Units] AS un ON un.[Id] = p.[UnitId]
            LEFT JOIN [catalog].[Categories] AS rc ON rc.[Id] = p.[EquivalenceRootCategoryId];
            """;

        private const string Categories = """
            CREATE OR ALTER VIEW [reporting].[Categories] AS
            SELECT c.[Id], c.[ParentId], c.[Name], c.[TargetMonths]
            FROM [catalog].[Categories] AS c;
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(Cards);
            migrationBuilder.Sql(Categories);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP VIEW IF EXISTS [reporting].[Categories];");
            migrationBuilder.Sql("DROP VIEW IF EXISTS [reporting].[Cards];");
        }
    }
}

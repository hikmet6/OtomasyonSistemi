using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Catalog.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OrderClassRelationsOrdinally : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_EquivalenceClassRelations_Ordered",
                schema: "catalog",
                table: "EquivalenceClassRelations");

            migrationBuilder.AddCheckConstraint(
                name: "CK_EquivalenceClassRelations_Ordered",
                schema: "catalog",
                table: "EquivalenceClassRelations",
                sql: "[ClassA] COLLATE Latin1_General_BIN2 < [ClassB] COLLATE Latin1_General_BIN2");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_EquivalenceClassRelations_Ordered",
                schema: "catalog",
                table: "EquivalenceClassRelations");

            migrationBuilder.AddCheckConstraint(
                name: "CK_EquivalenceClassRelations_Ordered",
                schema: "catalog",
                table: "EquivalenceClassRelations",
                sql: "[ClassA] < [ClassB]");
        }
    }
}

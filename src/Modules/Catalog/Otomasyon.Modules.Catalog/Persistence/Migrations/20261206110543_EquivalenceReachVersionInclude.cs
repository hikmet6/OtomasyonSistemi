using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Catalog.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class EquivalenceReachVersionInclude : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_EquivalenceReaches_CategoryId_BrandId",
                schema: "catalog",
                table: "EquivalenceReaches");

            migrationBuilder.CreateIndex(
                name: "IX_EquivalenceReaches_CategoryId_BrandId",
                schema: "catalog",
                table: "EquivalenceReaches",
                columns: new[] { "CategoryId", "BrandId" },
                unique: true)
                .Annotation("SqlServer:Include", new[] { "Version" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_EquivalenceReaches_CategoryId_BrandId",
                schema: "catalog",
                table: "EquivalenceReaches");

            migrationBuilder.CreateIndex(
                name: "IX_EquivalenceReaches_CategoryId_BrandId",
                schema: "catalog",
                table: "EquivalenceReaches",
                columns: new[] { "CategoryId", "BrandId" },
                unique: true);
        }
    }
}

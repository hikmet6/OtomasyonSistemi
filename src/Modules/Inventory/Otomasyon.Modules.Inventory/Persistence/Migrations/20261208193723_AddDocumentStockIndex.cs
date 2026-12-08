using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Inventory.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDocumentStockIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_StockQuants_Document_Stocked",
                schema: "inventory",
                table: "StockQuants",
                columns: new[] { "DocumentKind", "DocumentId" },
                filter: "[DocumentKind] <> 0 AND [Quantity] > 0")
                .Annotation("SqlServer:Include", new[] { "ProductId", "Quantity" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_StockQuants_Document_Stocked",
                schema: "inventory",
                table: "StockQuants");
        }
    }
}

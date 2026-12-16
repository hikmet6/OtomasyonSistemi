using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Inventory.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddMovementUserIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_CreatedBy_CreatedAt",
                schema: "inventory",
                table: "StockMovements",
                columns: new[] { "CreatedBy", "CreatedAt" },
                filter: "[CreatedBy] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_StockMovements_CreatedBy_CreatedAt",
                schema: "inventory",
                table: "StockMovements");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Inventory.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTransferSurpluses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TransferSurpluses",
                schema: "inventory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TransferId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    State = table.Column<byte>(type: "tinyint", nullable: false),
                    ResolvedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ResolvedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ResolveReason = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    MovementId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TransferSurpluses", x => x.Id);
                    table.CheckConstraint("CK_TransferSurpluses_Quantity", "[Quantity] > 0");
                    table.ForeignKey(
                        name: "FK_TransferSurpluses_StockMovements_MovementId",
                        column: x => x.MovementId,
                        principalSchema: "inventory",
                        principalTable: "StockMovements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TransferSurpluses_Transfers_TransferId",
                        column: x => x.TransferId,
                        principalSchema: "inventory",
                        principalTable: "Transfers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TransferSurpluses_MovementId",
                schema: "inventory",
                table: "TransferSurpluses",
                column: "MovementId",
                unique: true,
                filter: "[MovementId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_TransferSurpluses_TransferId_State",
                schema: "inventory",
                table: "TransferSurpluses",
                columns: new[] { "TransferId", "State" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The version before knows neither the reports nor the movements that decide on missing goods (22, 23).
            migrationBuilder.Sql(
                "IF EXISTS (SELECT 1 FROM [inventory].[TransferSurpluses]) OR EXISTS (SELECT 1 FROM [inventory].[StockMovements] WHERE [Kind] IN (22, 23)) " +
                "THROW 50006, N'Fazla mal bildirimi, gönderende kalan ya da kayıp mal kaydı var; bu sürümden geri dönülmez, yedekten dönün.', 1;");

            migrationBuilder.DropTable(
                name: "TransferSurpluses",
                schema: "inventory");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Inventory.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOrderTransfers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "OrderId",
                schema: "inventory",
                table: "Transfers",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "AllocatedQuantity",
                schema: "inventory",
                table: "TransferLines",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateIndex(
                name: "IX_Transfers_OrderId",
                schema: "inventory",
                table: "Transfers",
                column: "OrderId",
                filter: "[OrderId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovementLines_ToOrder",
                schema: "inventory",
                table: "StockMovementLines",
                column: "ToDocumentId",
                filter: "[ToDocumentKind] IN (1, 2)")
                .Annotation("SqlServer:Include", new[] { "MovementId" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_TransferLines_Allocated",
                schema: "inventory",
                table: "TransferLines",
                sql: "[AllocatedQuantity] >= 0 AND [AllocatedQuantity] <= [Quantity]");

            migrationBuilder.AddForeignKey(
                name: "FK_Transfers_Reservations_OrderId",
                schema: "inventory",
                table: "Transfers",
                column: "OrderId",
                principalSchema: "inventory",
                principalTable: "Reservations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The version before knows neither whose goods these are nor what the sender's shelves hold for them. A bound transfer
            // is never deleted, so where there is none, there is also no history entry (11 to 13) or receipt of one.
            migrationBuilder.Sql(
                "IF EXISTS (SELECT 1 FROM [inventory].[Transfers] WHERE [OrderId] IS NOT NULL) " +
                "THROW 50007, N'Müşteri siparişine bağlı transfer var; bu sürümden geri dönülmez, yedekten dönün.', 1;");

            migrationBuilder.DropForeignKey(
                name: "FK_Transfers_Reservations_OrderId",
                schema: "inventory",
                table: "Transfers");

            migrationBuilder.DropIndex(
                name: "IX_Transfers_OrderId",
                schema: "inventory",
                table: "Transfers");

            migrationBuilder.DropIndex(
                name: "IX_StockMovementLines_ToOrder",
                schema: "inventory",
                table: "StockMovementLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TransferLines_Allocated",
                schema: "inventory",
                table: "TransferLines");

            migrationBuilder.DropColumn(
                name: "OrderId",
                schema: "inventory",
                table: "Transfers");

            migrationBuilder.DropColumn(
                name: "AllocatedQuantity",
                schema: "inventory",
                table: "TransferLines");
        }
    }
}

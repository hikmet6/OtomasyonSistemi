using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Inventory.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTransfers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence(
                name: "TransferCodes",
                schema: "inventory");

            // No cache: a restart of the server would skip the cached codes.
            migrationBuilder.Sql("ALTER SEQUENCE [inventory].[TransferCodes] NO CACHE;");

            migrationBuilder.AddColumn<Guid>(
                name: "ToBranchId",
                schema: "inventory",
                table: "StockMovements",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Transfers",
                schema: "inventory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    SourceBranchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TargetBranchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<byte>(type: "tinyint", nullable: false),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    DispatchedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ReceivedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CancelledAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CancelledBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CancelReason = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Transfers", x => x.Id);
                    table.CheckConstraint("CK_Transfers_Branches", "[SourceBranchId] <> [TargetBranchId]");
                });

            migrationBuilder.CreateTable(
                name: "TransferLines",
                schema: "inventory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TransferId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LineNo = table.Column<int>(type: "int", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TransferLines", x => x.Id);
                    table.CheckConstraint("CK_TransferLines_Quantity", "[Quantity] > 0");
                    table.ForeignKey(
                        name: "FK_TransferLines_Transfers_TransferId",
                        column: x => x.TransferId,
                        principalSchema: "inventory",
                        principalTable: "Transfers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_ToBranchId_CreatedAt",
                schema: "inventory",
                table: "StockMovements",
                columns: new[] { "ToBranchId", "CreatedAt" },
                descending: new[] { false, true },
                filter: "[ToBranchId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_TransferLines_TransferId_ProductId",
                schema: "inventory",
                table: "TransferLines",
                columns: new[] { "TransferId", "ProductId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Transfers_CompanyId_Code",
                schema: "inventory",
                table: "Transfers",
                columns: new[] { "CompanyId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Transfers_SourceBranchId_Status",
                schema: "inventory",
                table: "Transfers",
                columns: new[] { "SourceBranchId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Transfers_TargetBranchId_Status",
                schema: "inventory",
                table: "Transfers",
                columns: new[] { "TargetBranchId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The version before knows neither a movement at two locations nor what goods under a transfer belong to.
            migrationBuilder.Sql(
                "IF EXISTS (SELECT 1 FROM [inventory].[StockMovements] WHERE [DocumentKind] = 3) OR EXISTS (SELECT 1 FROM [inventory].[Transfers]) " +
                "THROW 50004, N'Transfer ya da transfer hareketi var; bu sürümden geri dönülmez, yedekten dönün.', 1;");

            migrationBuilder.DropTable(
                name: "TransferLines",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "Transfers",
                schema: "inventory");

            migrationBuilder.DropIndex(
                name: "IX_StockMovements_ToBranchId_CreatedAt",
                schema: "inventory",
                table: "StockMovements");

            migrationBuilder.DropColumn(
                name: "ToBranchId",
                schema: "inventory",
                table: "StockMovements");

            migrationBuilder.DropSequence(
                name: "TransferCodes",
                schema: "inventory");
        }
    }
}

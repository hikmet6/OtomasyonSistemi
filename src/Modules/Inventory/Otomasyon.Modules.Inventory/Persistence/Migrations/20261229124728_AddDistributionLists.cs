using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Inventory.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDistributionLists : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence(
                name: "DistributionListCodes",
                schema: "inventory");

            // No cache: a restart of the server would skip the cached codes.
            migrationBuilder.Sql("ALTER SEQUENCE [inventory].[DistributionListCodes] NO CACHE;");

            migrationBuilder.CreateTable(
                name: "DistributionLists",
                schema: "inventory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    BranchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestHash = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ClosedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ClosedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DistributionLists", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DistributionListOrders",
                schema: "inventory",
                columns: table => new
                {
                    ListId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Position = table.Column<int>(type: "int", nullable: false),
                    IsOpen = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DistributionListOrders", x => new { x.ListId, x.OrderId });
                    table.ForeignKey(
                        name: "FK_DistributionListOrders_DistributionLists_ListId",
                        column: x => x.ListId,
                        principalSchema: "inventory",
                        principalTable: "DistributionLists",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_DistributionListOrders_Reservations_OrderId",
                        column: x => x.OrderId,
                        principalSchema: "inventory",
                        principalTable: "Reservations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DistributionListItems",
                schema: "inventory",
                columns: table => new
                {
                    ListId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DistributionListItems", x => new { x.ListId, x.OrderId, x.ProductId });
                    table.CheckConstraint("CK_DistributionListItems_Quantity", "[Quantity] > 0");
                    table.ForeignKey(
                        name: "FK_DistributionListItems_DistributionListOrders_ListId_OrderId",
                        columns: x => new { x.ListId, x.OrderId },
                        principalSchema: "inventory",
                        principalTable: "DistributionListOrders",
                        principalColumns: new[] { "ListId", "OrderId" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DistributionListOrders_OpenOrder",
                schema: "inventory",
                table: "DistributionListOrders",
                column: "OrderId",
                unique: true,
                filter: "[IsOpen] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_DistributionListOrders_OrderId",
                schema: "inventory",
                table: "DistributionListOrders",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_DistributionLists_BranchId_CreatedAt",
                schema: "inventory",
                table: "DistributionLists",
                columns: new[] { "BranchId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_DistributionLists_CompanyId_Code",
                schema: "inventory",
                table: "DistributionLists",
                columns: new[] { "CompanyId", "Code" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "IF EXISTS (SELECT 1 FROM [inventory].[DistributionLists]) " +
                "THROW 50008, N'Dağıtım listesi var; bu sürümden geri dönülmez, yedekten dönün.', 1;");

            migrationBuilder.DropTable(
                name: "DistributionListItems",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "DistributionListOrders",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "DistributionLists",
                schema: "inventory");

            migrationBuilder.DropSequence(
                name: "DistributionListCodes",
                schema: "inventory");
        }
    }
}

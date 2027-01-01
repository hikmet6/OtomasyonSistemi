using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Crm.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class QuoteOrders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "QuoteOrders",
                schema: "crm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    QuoteId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RevisionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestHash = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    State = table.Column<int>(type: "int", nullable: false),
                    BranchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DeliveryDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Priority = table.Column<int>(type: "int", nullable: false),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    OrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    OrderCode = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_QuoteOrders", x => x.Id);
                    table.CheckConstraint("CK_QuoteOrders_State", "([State] = 1 AND [OrderId] IS NULL AND [OrderCode] IS NULL) OR ([State] = 2 AND [OrderId] IS NOT NULL AND [OrderCode] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_QuoteOrders_QuoteRevisions_RevisionId",
                        column: x => x.RevisionId,
                        principalSchema: "crm",
                        principalTable: "QuoteRevisions",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_QuoteOrders_Quotes_QuoteId",
                        column: x => x.QuoteId,
                        principalSchema: "crm",
                        principalTable: "Quotes",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "QuoteOrderLines",
                schema: "crm",
                columns: table => new
                {
                    QuoteOrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LineNo = table.Column<int>(type: "int", nullable: false),
                    LineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UnitId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    UnitPrice = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Currency = table.Column<string>(type: "char(3)", unicode: false, fixedLength: true, maxLength: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_QuoteOrderLines", x => new { x.QuoteOrderId, x.LineNo });
                    table.CheckConstraint("CK_QuoteOrderLines_Values", "[Quantity] > 0 AND [UnitPrice] >= 0");
                    table.ForeignKey(
                        name: "FK_QuoteOrderLines_QuoteLines_LineId",
                        column: x => x.LineId,
                        principalSchema: "crm",
                        principalTable: "QuoteLines",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_QuoteOrderLines_QuoteOrders_QuoteOrderId",
                        column: x => x.QuoteOrderId,
                        principalSchema: "crm",
                        principalTable: "QuoteOrders",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_QuoteOrderLines_LineId",
                schema: "crm",
                table: "QuoteOrderLines",
                column: "LineId");

            migrationBuilder.CreateIndex(
                name: "IX_QuoteOrders_OnePending",
                schema: "crm",
                table: "QuoteOrders",
                column: "QuoteId",
                unique: true,
                filter: "[State] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_QuoteOrders_QuoteId",
                schema: "crm",
                table: "QuoteOrders",
                column: "QuoteId");

            migrationBuilder.CreateIndex(
                name: "IX_QuoteOrders_RevisionId",
                schema: "crm",
                table: "QuoteOrders",
                column: "RevisionId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "QuoteOrderLines",
                schema: "crm");

            migrationBuilder.DropTable(
                name: "QuoteOrders",
                schema: "crm");
        }
    }
}

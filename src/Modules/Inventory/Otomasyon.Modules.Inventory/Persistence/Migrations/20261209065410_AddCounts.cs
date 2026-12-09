using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Inventory.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence(
                name: "CountCodes",
                schema: "inventory");

            // Like ReservationCodes: no cached numbers to lose on a restart, so the codes have no gaps a restart made.
            migrationBuilder.Sql("ALTER SEQUENCE [inventory].[CountCodes] NO CACHE;");

            migrationBuilder.CreateTable(
                name: "CountSessions",
                schema: "inventory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    BranchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BinId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<byte>(type: "tinyint", nullable: false),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ReturnNote = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    SubmittedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    SubmittedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ReviewedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ReviewedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ReasonId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ReasonText = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    HadDifference = table.Column<bool>(type: "bit", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CountSessions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CountSessions_Bins_BinId",
                        column: x => x.BinId,
                        principalSchema: "inventory",
                        principalTable: "Bins",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CountLines",
                schema: "inventory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SessionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ConditionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    EnteredUnitId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    EnteredQuantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CountLines", x => x.Id);
                    table.CheckConstraint("CK_CountLines_Quantity", "[Quantity] > 0");
                    table.ForeignKey(
                        name: "FK_CountLines_CountSessions_SessionId",
                        column: x => x.SessionId,
                        principalSchema: "inventory",
                        principalTable: "CountSessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CountLines_StorageConditions_ConditionId",
                        column: x => x.ConditionId,
                        principalSchema: "inventory",
                        principalTable: "StorageConditions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CountResults",
                schema: "inventory",
                columns: table => new
                {
                    SessionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ConditionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SystemQuantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    CountedQuantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CountResults", x => new { x.SessionId, x.ProductId, x.ConditionId });
                    table.CheckConstraint("CK_CountResults_Quantities", "[SystemQuantity] >= 0 AND [CountedQuantity] >= 0");
                    table.ForeignKey(
                        name: "FK_CountResults_CountSessions_SessionId",
                        column: x => x.SessionId,
                        principalSchema: "inventory",
                        principalTable: "CountSessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CountResults_StorageConditions_ConditionId",
                        column: x => x.ConditionId,
                        principalSchema: "inventory",
                        principalTable: "StorageConditions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CountLines_ConditionId",
                schema: "inventory",
                table: "CountLines",
                column: "ConditionId");

            migrationBuilder.CreateIndex(
                name: "IX_CountLines_SessionId",
                schema: "inventory",
                table: "CountLines",
                column: "SessionId");

            migrationBuilder.CreateIndex(
                name: "IX_CountResults_ConditionId",
                schema: "inventory",
                table: "CountResults",
                column: "ConditionId");

            migrationBuilder.CreateIndex(
                name: "IX_CountResults_ProductId",
                schema: "inventory",
                table: "CountResults",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_CountSessions_BinId_Status_ReviewedAt",
                schema: "inventory",
                table: "CountSessions",
                columns: new[] { "BinId", "Status", "ReviewedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CountSessions_BranchId_Status_CreatedAt",
                schema: "inventory",
                table: "CountSessions",
                columns: new[] { "BranchId", "Status", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CountSessions_CompanyId_Code",
                schema: "inventory",
                table: "CountSessions",
                columns: new[] { "CompanyId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CountSessions_OpenBin",
                schema: "inventory",
                table: "CountSessions",
                column: "BinId",
                unique: true,
                filter: "[Status] IN (1, 2)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CountLines",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "CountResults",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "CountSessions",
                schema: "inventory");

            migrationBuilder.DropSequence(
                name: "CountCodes",
                schema: "inventory");
        }
    }
}

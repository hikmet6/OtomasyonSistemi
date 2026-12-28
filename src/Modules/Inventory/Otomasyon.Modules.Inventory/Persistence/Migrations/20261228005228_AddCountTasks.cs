using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Inventory.Persistence.Migrations
{
    /// <summary>
    /// T2-05: count tasks and "Bulunamadı" marks (K1). It only adds the two tables: nothing of a pick list, a count or the stock
    /// is rewritten, and going back drops them with the marks in them.
    /// </summary>
    public partial class AddCountTasks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CountTasks",
                schema: "inventory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BranchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BinId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ClosedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ClosedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CloseKind = table.Column<byte>(type: "tinyint", nullable: true),
                    CountId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CountTasks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CountTasks_Bins_BinId",
                        column: x => x.BinId,
                        principalSchema: "inventory",
                        principalTable: "Bins",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CountTasks_CountSessions_CountId",
                        column: x => x.CountId,
                        principalSchema: "inventory",
                        principalTable: "CountSessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ShelfMisses",
                schema: "inventory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TaskId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PickListId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BinId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ConditionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BatchId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    MissingQuantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    PickedQuantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    SystemQuantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    WithdrawnAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    WithdrawnBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShelfMisses", x => x.Id);
                    table.CheckConstraint("CK_ShelfMisses_Quantities", "[MissingQuantity] > 0 AND [PickedQuantity] >= 0 AND [SystemQuantity] > 0");
                    table.ForeignKey(
                        name: "FK_ShelfMisses_Batches_BatchId",
                        column: x => x.BatchId,
                        principalSchema: "inventory",
                        principalTable: "Batches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ShelfMisses_Bins_BinId",
                        column: x => x.BinId,
                        principalSchema: "inventory",
                        principalTable: "Bins",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ShelfMisses_CountTasks_TaskId",
                        column: x => x.TaskId,
                        principalSchema: "inventory",
                        principalTable: "CountTasks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ShelfMisses_PickListLines_LineId",
                        column: x => x.LineId,
                        principalSchema: "inventory",
                        principalTable: "PickListLines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ShelfMisses_PickLists_PickListId",
                        column: x => x.PickListId,
                        principalSchema: "inventory",
                        principalTable: "PickLists",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ShelfMisses_StorageConditions_ConditionId",
                        column: x => x.ConditionId,
                        principalSchema: "inventory",
                        principalTable: "StorageConditions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CountTasks_BranchId_ClosedAt",
                schema: "inventory",
                table: "CountTasks",
                columns: new[] { "BranchId", "ClosedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CountTasks_CountId",
                schema: "inventory",
                table: "CountTasks",
                column: "CountId");

            migrationBuilder.CreateIndex(
                name: "IX_CountTasks_OpenBin",
                schema: "inventory",
                table: "CountTasks",
                column: "BinId",
                unique: true,
                filter: "[ClosedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ShelfMisses_BatchId",
                schema: "inventory",
                table: "ShelfMisses",
                column: "BatchId");

            migrationBuilder.CreateIndex(
                name: "IX_ShelfMisses_BinId",
                schema: "inventory",
                table: "ShelfMisses",
                column: "BinId");

            migrationBuilder.CreateIndex(
                name: "IX_ShelfMisses_CompanyId_CreatedAt",
                schema: "inventory",
                table: "ShelfMisses",
                columns: new[] { "CompanyId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ShelfMisses_ConditionId",
                schema: "inventory",
                table: "ShelfMisses",
                column: "ConditionId");

            migrationBuilder.CreateIndex(
                name: "IX_ShelfMisses_LineId",
                schema: "inventory",
                table: "ShelfMisses",
                column: "LineId");

            migrationBuilder.CreateIndex(
                name: "IX_ShelfMisses_LiveLine",
                schema: "inventory",
                table: "ShelfMisses",
                columns: new[] { "TaskId", "LineId" },
                unique: true,
                filter: "[WithdrawnAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ShelfMisses_PickListId",
                schema: "inventory",
                table: "ShelfMisses",
                column: "PickListId");

            migrationBuilder.CreateIndex(
                name: "IX_ShelfMisses_ProductId",
                schema: "inventory",
                table: "ShelfMisses",
                column: "ProductId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ShelfMisses",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "CountTasks",
                schema: "inventory");
        }
    }
}

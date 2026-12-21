using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Inventory.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPutaway : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence(
                name: "PutawayCodes",
                schema: "inventory");

            // Like the other document codes: no cached numbers to lose on a restart, so the codes have no gaps a restart made.
            migrationBuilder.Sql("ALTER SEQUENCE [inventory].[PutawayCodes] NO CACHE;");

            migrationBuilder.CreateTable(
                name: "PutawayLists",
                schema: "inventory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    BranchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceDocumentKind = table.Column<byte>(type: "tinyint", nullable: false),
                    SourceDocumentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ClosedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ClosedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CloseKind = table.Column<byte>(type: "tinyint", nullable: true),
                    CloseReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PutawayLists", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PutawayListLines",
                schema: "inventory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ListId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LineNo = table.Column<int>(type: "int", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ConditionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PlannedQuantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    SuggestedBinId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PutawayListLines", x => x.Id);
                    table.CheckConstraint("CK_PutawayListLines_Quantity", "[PlannedQuantity] > 0");
                    table.ForeignKey(
                        name: "FK_PutawayListLines_Bins_SuggestedBinId",
                        column: x => x.SuggestedBinId,
                        principalSchema: "inventory",
                        principalTable: "Bins",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PutawayListLines_PutawayLists_ListId",
                        column: x => x.ListId,
                        principalSchema: "inventory",
                        principalTable: "PutawayLists",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PutawayListLines_StorageConditions_ConditionId",
                        column: x => x.ConditionId,
                        principalSchema: "inventory",
                        principalTable: "StorageConditions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Batches_SourceDocument",
                schema: "inventory",
                table: "Batches",
                columns: new[] { "SourceDocumentKind", "SourceDocumentId" },
                filter: "[SourceDocumentKind] <> 0");

            migrationBuilder.CreateIndex(
                name: "IX_PutawayListLines_ConditionId",
                schema: "inventory",
                table: "PutawayListLines",
                column: "ConditionId");

            migrationBuilder.CreateIndex(
                name: "IX_PutawayListLines_ListId_ProductId_ConditionId",
                schema: "inventory",
                table: "PutawayListLines",
                columns: new[] { "ListId", "ProductId", "ConditionId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PutawayListLines_ProductId",
                schema: "inventory",
                table: "PutawayListLines",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_PutawayListLines_SuggestedBinId",
                schema: "inventory",
                table: "PutawayListLines",
                column: "SuggestedBinId");

            migrationBuilder.CreateIndex(
                name: "IX_PutawayLists_BranchId_ClosedAt",
                schema: "inventory",
                table: "PutawayLists",
                columns: new[] { "BranchId", "ClosedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PutawayLists_CompanyId_Code",
                schema: "inventory",
                table: "PutawayLists",
                columns: new[] { "CompanyId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PutawayLists_SourceDocumentKind_SourceDocumentId",
                schema: "inventory",
                table: "PutawayLists",
                columns: new[] { "SourceDocumentKind", "SourceDocumentId" },
                filter: "[SourceDocumentKind] <> 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PutawayListLines",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "PutawayLists",
                schema: "inventory");

            migrationBuilder.DropIndex(
                name: "IX_Batches_SourceDocument",
                schema: "inventory",
                table: "Batches");

            migrationBuilder.DropSequence(
                name: "PutawayCodes",
                schema: "inventory");
        }
    }
}

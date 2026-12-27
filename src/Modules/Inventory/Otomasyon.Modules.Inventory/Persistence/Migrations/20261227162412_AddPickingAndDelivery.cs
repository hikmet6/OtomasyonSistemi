using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Inventory.Persistence.Migrations
{
    /// <summary>
    /// T2-04: pick lists (K1), delivery slips (K13) and sale price corrections (K25). It only adds tables: past deliveries and
    /// sales get no slip, and open orders can be picked at once. Going back is refused once a movement of the kind Pick, a
    /// slip or a price correction was written; the version before knows none of them.
    /// </summary>
    public partial class AddPickingAndDelivery : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence(
                name: "DeliveryNoteCodes",
                schema: "inventory");

            migrationBuilder.CreateSequence(
                name: "PickListCodes",
                schema: "inventory");

            // No cache: a restart of the server would skip the cached codes.
            migrationBuilder.Sql("ALTER SEQUENCE [inventory].[DeliveryNoteCodes] NO CACHE;");
            migrationBuilder.Sql("ALTER SEQUENCE [inventory].[PickListCodes] NO CACHE;");

            migrationBuilder.CreateTable(
                name: "DeliveryNotes",
                schema: "inventory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    BranchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PartyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    MovementId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReceivedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeliveryNotes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DeliveryNotes_Reservations_OrderId",
                        column: x => x.OrderId,
                        principalSchema: "inventory",
                        principalTable: "Reservations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PickLists",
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
                    table.PrimaryKey("PK_PickLists", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SalePriceCorrections",
                schema: "inventory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MovementId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Sequence = table.Column<int>(type: "int", nullable: false),
                    UnitPrice = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Currency = table.Column<string>(type: "char(3)", unicode: false, fixedLength: true, maxLength: 3, nullable: false),
                    Rate = table.Column<decimal>(type: "decimal(18,6)", precision: 18, scale: 6, nullable: true),
                    PreviousUnitPrice = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true),
                    PreviousCurrency = table.Column<string>(type: "char(3)", unicode: false, fixedLength: true, maxLength: 3, nullable: true),
                    PreviousRate = table.Column<decimal>(type: "decimal(18,6)", precision: 18, scale: 6, nullable: true),
                    EnteredFactor = table.Column<decimal>(type: "decimal(18,6)", precision: 18, scale: 6, nullable: true),
                    Note = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SalePriceCorrections", x => x.Id);
                    table.CheckConstraint("CK_SalePriceCorrections_Values", "[Sequence] > 0 AND [UnitPrice] >= 0 AND ([EnteredFactor] IS NULL OR [EnteredFactor] > 0)");
                    table.ForeignKey(
                        name: "FK_SalePriceCorrections_StockMovements_MovementId",
                        column: x => x.MovementId,
                        principalSchema: "inventory",
                        principalTable: "StockMovements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PickListLines",
                schema: "inventory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ListId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LineNo = table.Column<int>(type: "int", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ConditionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BatchId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    SuggestedBinId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PlannedQuantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PickListLines", x => x.Id);
                    table.CheckConstraint("CK_PickListLines_Quantity", "[PlannedQuantity] > 0");
                    table.ForeignKey(
                        name: "FK_PickListLines_Batches_BatchId",
                        column: x => x.BatchId,
                        principalSchema: "inventory",
                        principalTable: "Batches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PickListLines_Bins_SuggestedBinId",
                        column: x => x.SuggestedBinId,
                        principalSchema: "inventory",
                        principalTable: "Bins",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PickListLines_PickLists_ListId",
                        column: x => x.ListId,
                        principalSchema: "inventory",
                        principalTable: "PickLists",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PickListLines_StorageConditions_ConditionId",
                        column: x => x.ConditionId,
                        principalSchema: "inventory",
                        principalTable: "StorageConditions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PickListPicks",
                schema: "inventory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ListId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MovementId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PickListPicks", x => x.Id);
                    table.CheckConstraint("CK_PickListPicks_Quantity", "[Quantity] > 0");
                    table.ForeignKey(
                        name: "FK_PickListPicks_PickListLines_LineId",
                        column: x => x.LineId,
                        principalSchema: "inventory",
                        principalTable: "PickListLines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PickListPicks_PickLists_ListId",
                        column: x => x.ListId,
                        principalSchema: "inventory",
                        principalTable: "PickLists",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DeliveryNotes_BranchId_CreatedAt",
                schema: "inventory",
                table: "DeliveryNotes",
                columns: new[] { "BranchId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_DeliveryNotes_CompanyId_Code",
                schema: "inventory",
                table: "DeliveryNotes",
                columns: new[] { "CompanyId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DeliveryNotes_MovementId",
                schema: "inventory",
                table: "DeliveryNotes",
                column: "MovementId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DeliveryNotes_OrderId",
                schema: "inventory",
                table: "DeliveryNotes",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_DeliveryNotes_PartyId_CreatedAt",
                schema: "inventory",
                table: "DeliveryNotes",
                columns: new[] { "PartyId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PickListLines_BatchId",
                schema: "inventory",
                table: "PickListLines",
                column: "BatchId");

            migrationBuilder.CreateIndex(
                name: "IX_PickListLines_ConditionId",
                schema: "inventory",
                table: "PickListLines",
                column: "ConditionId");

            migrationBuilder.CreateIndex(
                name: "IX_PickListLines_ListId_LineNo",
                schema: "inventory",
                table: "PickListLines",
                columns: new[] { "ListId", "LineNo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PickListLines_ProductId",
                schema: "inventory",
                table: "PickListLines",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_PickListLines_SuggestedBinId",
                schema: "inventory",
                table: "PickListLines",
                column: "SuggestedBinId");

            migrationBuilder.CreateIndex(
                name: "IX_PickListPicks_LineId_MovementId",
                schema: "inventory",
                table: "PickListPicks",
                columns: new[] { "LineId", "MovementId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PickListPicks_ListId",
                schema: "inventory",
                table: "PickListPicks",
                column: "ListId");

            migrationBuilder.CreateIndex(
                name: "IX_PickListPicks_MovementId",
                schema: "inventory",
                table: "PickListPicks",
                column: "MovementId");

            migrationBuilder.CreateIndex(
                name: "IX_PickLists_BranchId_ClosedAt",
                schema: "inventory",
                table: "PickLists",
                columns: new[] { "BranchId", "ClosedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PickLists_CompanyId_Code",
                schema: "inventory",
                table: "PickLists",
                columns: new[] { "CompanyId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PickLists_OpenSource",
                schema: "inventory",
                table: "PickLists",
                columns: new[] { "SourceDocumentKind", "SourceDocumentId" },
                unique: true,
                filter: "[ClosedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PickLists_SourceDocumentId",
                schema: "inventory",
                table: "PickLists",
                column: "SourceDocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_SalePriceCorrections_MovementId_ProductId_Sequence",
                schema: "inventory",
                table: "SalePriceCorrections",
                columns: new[] { "MovementId", "ProductId", "Sequence" },
                unique: true);

            // A slip names what a customer was given, a price correction who changed a sale's price: both are only ever added,
            // like the ledger. CREATE TRIGGER must be the first statement of its batch, hence EXEC.
            migrationBuilder.Sql(
                "EXEC(N'CREATE TRIGGER [inventory].[TR_DeliveryNotes_Immutable] ON [inventory].[DeliveryNotes] INSTEAD OF UPDATE, DELETE AS " +
                "BEGIN SET NOCOUNT ON; " +
                "THROW 50001, N''Teslim fişleri değiştirilemez ve silinemez; hareketi geri alın.'', 1; END');");
            migrationBuilder.Sql(
                "EXEC(N'CREATE TRIGGER [inventory].[TR_SalePriceCorrections_Immutable] ON [inventory].[SalePriceCorrections] INSTEAD OF UPDATE, DELETE AS " +
                "BEGIN SET NOCOUNT ON; " +
                "THROW 50001, N''Satış fiyatı düzeltmeleri değiştirilemez ve silinemez; yeni bir düzeltme yazın.'', 1; END');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "IF EXISTS (SELECT 1 FROM [inventory].[StockMovements] WHERE [Kind] = 19) OR EXISTS (SELECT 1 FROM [inventory].[DeliveryNotes]) " +
                "OR EXISTS (SELECT 1 FROM [inventory].[SalePriceCorrections]) " +
                "THROW 50003, N'Toplama hareketi, teslim fişi ya da satış fiyatı düzeltmesi var; bu sürümden geri dönülmez, yedekten dönün.', 1;");

            migrationBuilder.Sql("DROP TRIGGER IF EXISTS [inventory].[TR_DeliveryNotes_Immutable];");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS [inventory].[TR_SalePriceCorrections_Immutable];");

            migrationBuilder.DropTable(
                name: "DeliveryNotes",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "PickListPicks",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "SalePriceCorrections",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "PickListLines",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "PickLists",
                schema: "inventory");

            migrationBuilder.DropSequence(
                name: "DeliveryNoteCodes",
                schema: "inventory");

            migrationBuilder.DropSequence(
                name: "PickListCodes",
                schema: "inventory");
        }
    }
}

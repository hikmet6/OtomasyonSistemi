using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Inventory.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddStockCore : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CountLockId",
                schema: "inventory",
                table: "Bins",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Batches",
                schema: "inventory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReceiptDate = table.Column<DateOnly>(type: "date", nullable: false),
                    LotNo = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    SupplierId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    SourceDocumentKind = table.Column<byte>(type: "tinyint", nullable: false),
                    SourceDocumentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UnitCost = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true),
                    CostCurrency = table.Column<string>(type: "char(3)", unicode: false, fixedLength: true, maxLength: 3, nullable: true),
                    CostRate = table.Column<decimal>(type: "decimal(18,6)", precision: 18, scale: 6, nullable: true),
                    Fingerprint = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Batches", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "StockMovements",
                schema: "inventory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<byte>(type: "tinyint", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    PartyId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DocumentKind = table.Column<byte>(type: "tinyint", nullable: false),
                    DocumentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IdempotencyKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    RequestHash = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: true),
                    ReversesMovementId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockMovements", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "StorageConditions",
                schema: "inventory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    SearchKey = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Priority = table.Column<int>(type: "int", nullable: false),
                    IsDefault = table.Column<bool>(type: "bit", nullable: false),
                    IsUnspecified = table.Column<bool>(type: "bit", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StorageConditions", x => x.Id);
                    table.CheckConstraint("CK_StorageConditions_Priority", "[Priority] BETWEEN 1 AND 99");
                });

            migrationBuilder.CreateTable(
                name: "StockMovementLines",
                schema: "inventory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MovementId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LineNo = table.Column<int>(type: "int", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    EnteredUnitId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    EnteredQuantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: true),
                    FromBinId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    FromConditionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    FromDocumentKind = table.Column<byte>(type: "tinyint", nullable: false),
                    FromDocumentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ToBinId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ToConditionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ToDocumentKind = table.Column<byte>(type: "tinyint", nullable: false),
                    ToDocumentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BatchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UnitPrice = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true),
                    PriceCurrency = table.Column<string>(type: "char(3)", unicode: false, fixedLength: true, maxLength: 3, nullable: true),
                    PriceRate = table.Column<decimal>(type: "decimal(18,6)", precision: 18, scale: 6, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockMovementLines", x => x.Id);
                    table.CheckConstraint("CK_StockMovementLines_Place", "[FromBinId] IS NOT NULL OR [ToBinId] IS NOT NULL");
                    table.CheckConstraint("CK_StockMovementLines_Quantity", "[Quantity] > 0");
                    table.ForeignKey(
                        name: "FK_StockMovementLines_Batches_BatchId",
                        column: x => x.BatchId,
                        principalSchema: "inventory",
                        principalTable: "Batches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StockMovementLines_Bins_FromBinId",
                        column: x => x.FromBinId,
                        principalSchema: "inventory",
                        principalTable: "Bins",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StockMovementLines_Bins_ToBinId",
                        column: x => x.ToBinId,
                        principalSchema: "inventory",
                        principalTable: "Bins",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StockMovementLines_StockMovements_MovementId",
                        column: x => x.MovementId,
                        principalSchema: "inventory",
                        principalTable: "StockMovements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StockMovementLines_StorageConditions_FromConditionId",
                        column: x => x.FromConditionId,
                        principalSchema: "inventory",
                        principalTable: "StorageConditions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StockMovementLines_StorageConditions_ToConditionId",
                        column: x => x.ToConditionId,
                        principalSchema: "inventory",
                        principalTable: "StorageConditions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "StockQuants",
                schema: "inventory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BinId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BranchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BinKind = table.Column<byte>(type: "tinyint", nullable: false),
                    BatchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ConditionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DocumentKind = table.Column<byte>(type: "tinyint", nullable: false),
                    DocumentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockQuants", x => x.Id);
                    table.CheckConstraint("CK_StockQuants_Quantity", "[Quantity] >= 0");
                    table.ForeignKey(
                        name: "FK_StockQuants_Batches_BatchId",
                        column: x => x.BatchId,
                        principalSchema: "inventory",
                        principalTable: "Batches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StockQuants_Bins_BinId",
                        column: x => x.BinId,
                        principalSchema: "inventory",
                        principalTable: "Bins",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StockQuants_StorageConditions_ConditionId",
                        column: x => x.ConditionId,
                        principalSchema: "inventory",
                        principalTable: "StorageConditions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Batches_ProductId_Fingerprint",
                schema: "inventory",
                table: "Batches",
                columns: new[] { "ProductId", "Fingerprint" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Batches_ProductId_ReceiptDate",
                schema: "inventory",
                table: "Batches",
                columns: new[] { "ProductId", "ReceiptDate" });

            migrationBuilder.CreateIndex(
                name: "IX_StockMovementLines_BatchId",
                schema: "inventory",
                table: "StockMovementLines",
                column: "BatchId");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovementLines_FromBinId",
                schema: "inventory",
                table: "StockMovementLines",
                column: "FromBinId",
                filter: "[FromBinId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovementLines_FromConditionId",
                schema: "inventory",
                table: "StockMovementLines",
                column: "FromConditionId");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovementLines_MovementId_LineNo",
                schema: "inventory",
                table: "StockMovementLines",
                columns: new[] { "MovementId", "LineNo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StockMovementLines_ProductId_Id",
                schema: "inventory",
                table: "StockMovementLines",
                columns: new[] { "ProductId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_StockMovementLines_ToBinId",
                schema: "inventory",
                table: "StockMovementLines",
                column: "ToBinId",
                filter: "[ToBinId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovementLines_ToConditionId",
                schema: "inventory",
                table: "StockMovementLines",
                column: "ToConditionId");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_CompanyId_IdempotencyKey",
                schema: "inventory",
                table: "StockMovements",
                columns: new[] { "CompanyId", "IdempotencyKey" },
                unique: true,
                filter: "[IdempotencyKey] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_CreatedAt",
                schema: "inventory",
                table: "StockMovements",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_DocumentKind_DocumentId",
                schema: "inventory",
                table: "StockMovements",
                columns: new[] { "DocumentKind", "DocumentId" });

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_ReversesMovementId",
                schema: "inventory",
                table: "StockMovements",
                column: "ReversesMovementId",
                unique: true,
                filter: "[ReversesMovementId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_StockQuants_BatchId",
                schema: "inventory",
                table: "StockQuants",
                column: "BatchId");

            migrationBuilder.CreateIndex(
                name: "IX_StockQuants_BinId_Stocked",
                schema: "inventory",
                table: "StockQuants",
                column: "BinId",
                filter: "[Quantity] > 0")
                .Annotation("SqlServer:Include", new[] { "ProductId", "BatchId", "ConditionId", "Quantity" });

            migrationBuilder.CreateIndex(
                name: "IX_StockQuants_ConditionId",
                schema: "inventory",
                table: "StockQuants",
                column: "ConditionId");

            migrationBuilder.CreateIndex(
                name: "IX_StockQuants_Key",
                schema: "inventory",
                table: "StockQuants",
                columns: new[] { "ProductId", "BinId", "BatchId", "ConditionId", "DocumentKind", "DocumentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StockQuants_ProductId_Stocked",
                schema: "inventory",
                table: "StockQuants",
                column: "ProductId",
                filter: "[Quantity] > 0")
                .Annotation("SqlServer:Include", new[] { "BranchId", "BinKind", "ConditionId", "Quantity" });

            migrationBuilder.CreateIndex(
                name: "IX_StorageConditions_CompanyId_SearchKey",
                schema: "inventory",
                table: "StorageConditions",
                columns: new[] { "CompanyId", "SearchKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StorageConditions_Unspecified",
                schema: "inventory",
                table: "StorageConditions",
                column: "CompanyId",
                unique: true,
                filter: "[IsUnspecified] = 1");

            // The ledger is append-only (ADR 0003, 0007): any UPDATE or DELETE of a movement or a line fails before it runs, whoever sends
            // it. CREATE TRIGGER must be the first statement of its batch, hence EXEC.
            foreach (var (table, trigger) in new[] { ("StockMovements", "TR_StockMovements_Immutable"), ("StockMovementLines", "TR_StockMovementLines_Immutable") })
            {
                migrationBuilder.Sql(
                    $"EXEC(N'CREATE TRIGGER [inventory].[{trigger}] ON [inventory].[{table}] INSTEAD OF UPDATE, DELETE AS " +
                    "BEGIN SET NOCOUNT ON; " +
                    "THROW 50001, N''Stok hareketleri değiştirilemez ve silinemez; düzeltme ters hareketle yapılır.'', 1; END');");
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "StockMovementLines",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "StockQuants",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "StockMovements",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "Batches",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "StorageConditions",
                schema: "inventory");

            migrationBuilder.DropColumn(
                name: "CountLockId",
                schema: "inventory",
                table: "Bins");
        }
    }
}

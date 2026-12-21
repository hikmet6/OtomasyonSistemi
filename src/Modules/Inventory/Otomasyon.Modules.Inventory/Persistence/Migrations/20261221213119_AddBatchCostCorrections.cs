using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Inventory.Persistence.Migrations
{
    /// <summary>
    /// T2-01, K10: the append-only price corrections of a batch. The batch and the ledger stay as they are (ADR 0007); the price
    /// that stands is the latest correction, read by the reporting views.
    /// </summary>
    public partial class AddBatchCostCorrections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BatchCostCorrections",
                schema: "inventory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BatchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Sequence = table.Column<int>(type: "int", nullable: false),
                    UnitCost = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Currency = table.Column<string>(type: "char(3)", unicode: false, fixedLength: true, maxLength: 3, nullable: false),
                    Rate = table.Column<decimal>(type: "decimal(18,6)", precision: 18, scale: 6, nullable: true),
                    PreviousUnitCost = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true),
                    PreviousCurrency = table.Column<string>(type: "char(3)", unicode: false, fixedLength: true, maxLength: 3, nullable: true),
                    PreviousRate = table.Column<decimal>(type: "decimal(18,6)", precision: 18, scale: 6, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BatchCostCorrections", x => x.Id);
                    table.CheckConstraint("CK_BatchCostCorrections_Values", "[Sequence] > 0 AND [UnitCost] >= 0");
                    table.ForeignKey(
                        name: "FK_BatchCostCorrections_Batches_BatchId",
                        column: x => x.BatchId,
                        principalSchema: "inventory",
                        principalTable: "Batches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BatchCostCorrections_BatchId_Sequence",
                schema: "inventory",
                table: "BatchCostCorrections",
                columns: new[] { "BatchId", "Sequence" },
                unique: true);

            // A price write is the trace of who changed a batch's cost (T2-01, K10, owner ruling S2): like the batches and the
            // ledger it is only ever added. CREATE TRIGGER must be the first statement of its batch, hence EXEC.
            migrationBuilder.Sql(
                "EXEC(N'CREATE TRIGGER [inventory].[TR_BatchCostCorrections_Immutable] ON [inventory].[BatchCostCorrections] INSTEAD OF UPDATE, DELETE AS " +
                "BEGIN SET NOCOUNT ON; " +
                "THROW 50001, N''Fiyat düzeltmeleri değiştirilemez ve silinemez; yeni bir düzeltme yazın.'', 1; END');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS [inventory].[TR_BatchCostCorrections_Immutable];");

            migrationBuilder.DropTable(
                name: "BatchCostCorrections",
                schema: "inventory");
        }
    }
}

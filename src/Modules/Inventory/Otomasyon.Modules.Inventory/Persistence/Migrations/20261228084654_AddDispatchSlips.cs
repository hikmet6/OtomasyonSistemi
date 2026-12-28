using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Inventory.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDispatchSlips : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence(
                name: "DispatchSlipCodes",
                schema: "inventory");

            // No cache: a restart of the server would skip the cached codes.
            migrationBuilder.Sql("ALTER SEQUENCE [inventory].[DispatchSlipCodes] NO CACHE;");

            migrationBuilder.CreateTable(
                name: "TransferDispatchSlips",
                schema: "inventory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    TransferId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MovementId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TransferDispatchSlips", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TransferDispatchSlips_StockMovements_MovementId",
                        column: x => x.MovementId,
                        principalSchema: "inventory",
                        principalTable: "StockMovements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TransferDispatchSlips_Transfers_TransferId",
                        column: x => x.TransferId,
                        principalSchema: "inventory",
                        principalTable: "Transfers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TransferDispatchSlips_CompanyId_Code",
                schema: "inventory",
                table: "TransferDispatchSlips",
                columns: new[] { "CompanyId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TransferDispatchSlips_MovementId",
                schema: "inventory",
                table: "TransferDispatchSlips",
                column: "MovementId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TransferDispatchSlips_TransferId",
                schema: "inventory",
                table: "TransferDispatchSlips",
                column: "TransferId");

            // A slip went with the vehicle, so its row is only added, like the ledger. CREATE TRIGGER must be the first
            // statement of its batch, hence EXEC.
            migrationBuilder.Sql(
                "EXEC(N'CREATE TRIGGER [inventory].[TR_TransferDispatchSlips_Immutable] ON [inventory].[TransferDispatchSlips] INSTEAD OF UPDATE, DELETE AS " +
                "BEGIN SET NOCOUNT ON; " +
                "THROW 50001, N''Sevk fişleri değiştirilemez ve silinemez.'', 1; END');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "IF EXISTS (SELECT 1 FROM [inventory].[TransferDispatchSlips]) " +
                "THROW 50005, N'Sevk fişi var; bu sürümden geri dönülmez, yedekten dönün.', 1;");

            migrationBuilder.Sql("DROP TRIGGER IF EXISTS [inventory].[TR_TransferDispatchSlips_Immutable];");

            migrationBuilder.DropTable(
                name: "TransferDispatchSlips",
                schema: "inventory");

            migrationBuilder.DropSequence(
                name: "DispatchSlipCodes",
                schema: "inventory");
        }
    }
}

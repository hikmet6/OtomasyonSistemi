using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Inventory.Persistence.Migrations
{
    /// <summary>
    /// The location on the movement itself (issue 15, the brief's conditional fix 2; review 15 I-2): Hareket Geçmişi for one
    /// location, and every reader limited to some locations, filtered on a value the reporting view worked out row by row
    /// from the first line's bins. The column is filled for the movements already written, from that same first line, with
    /// the ledger's immutability trigger off for the one UPDATE and on again in the same transaction; the engine writes it
    /// from now on. The index keeps a location's movements newest first, with their writers for the user filter.
    /// Rolling back: the Reporting migration <c>ReadMovementBranch</c> reads this column in views that are not schema-bound,
    /// so undo Reporting below it first; dropping the column under it would succeed and break every report at query time.
    /// </summary>
    public partial class AddMovementBranch : Migration
    {
        /// <summary>
        /// Fills the location of the movements written before the column, from their first line (to-bin, else from-bin).
        /// <c>XACT_ABORT</c> and its own transaction (nested in the migration's) make any error undo the trigger's disable too,
        /// also when the batch is run by hand outside a migration.
        /// </summary>
        internal const string BackfillSql = """
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            DISABLE TRIGGER [inventory].[TR_StockMovements_Immutable] ON [inventory].[StockMovements];
            UPDATE m SET m.[BranchId] = (
                SELECT COALESCE(tb.[BranchId], fb.[BranchId])
                FROM [inventory].[StockMovementLines] AS l
                LEFT JOIN [inventory].[Bins] AS tb ON tb.[Id] = l.[ToBinId]
                LEFT JOIN [inventory].[Bins] AS fb ON fb.[Id] = l.[FromBinId]
                WHERE l.[MovementId] = m.[Id] AND l.[LineNo] = 1)
            FROM [inventory].[StockMovements] AS m
            WHERE m.[BranchId] IS NULL;
            ENABLE TRIGGER [inventory].[TR_StockMovements_Immutable] ON [inventory].[StockMovements];
            COMMIT TRANSACTION;
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "BranchId",
                schema: "inventory",
                table: "StockMovements",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.Sql(BackfillSql);

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_BranchId_CreatedAt",
                schema: "inventory",
                table: "StockMovements",
                columns: new[] { "BranchId", "CreatedAt" },
                descending: new[] { false, true },
                filter: "[BranchId] IS NOT NULL")
                .Annotation("SqlServer:Include", new[] { "CreatedBy" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_StockMovements_BranchId_CreatedAt",
                schema: "inventory",
                table: "StockMovements");

            migrationBuilder.DropColumn(
                name: "BranchId",
                schema: "inventory",
                table: "StockMovements");
        }
    }
}

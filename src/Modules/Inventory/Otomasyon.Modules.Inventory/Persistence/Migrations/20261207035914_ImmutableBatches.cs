using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Inventory.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ImmutableBatches : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // A batch's supplier, receipt date, lot and cost are the trace (S3) and the fingerprint inputs: like the ledger, it
            // is only ever added (issue 10 fix, review M-9). CREATE TRIGGER must be the first statement of its batch, hence EXEC.
            migrationBuilder.Sql(
                "EXEC(N'CREATE TRIGGER [inventory].[TR_Batches_Immutable] ON [inventory].[Batches] INSTEAD OF UPDATE, DELETE AS " +
                "BEGIN SET NOCOUNT ON; " +
                "THROW 50001, N''Partiler değiştirilemez ve silinemez; tedarikçi, giriş tarihi ve maliyet izdir.'', 1; END');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER [inventory].[TR_Batches_Immutable];");
        }
    }
}

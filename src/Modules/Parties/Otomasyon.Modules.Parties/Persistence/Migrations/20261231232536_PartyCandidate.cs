using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Parties.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PartyCandidate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsCandidate",
                schema: "parties",
                table: "Parties",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "WasCustomer",
                schema: "parties",
                table: "Parties",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "WasSupplier",
                schema: "parties",
                table: "Parties",
                type: "bit",
                nullable: false,
                defaultValue: false);

            // The cards of today remember the roles they have; one that lost a role before cannot be told.
            migrationBuilder.Sql("UPDATE [parties].[Parties] SET [WasCustomer] = [IsCustomer], [WasSupplier] = [IsSupplier] WHERE [IsCustomer] = 1 OR [IsSupplier] = 1;");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Parties_Candidate",
                schema: "parties",
                table: "Parties",
                sql: "[IsCandidate] = 0 OR ([IsCustomer] = 0 AND [WasCustomer] = 0)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Parties_Candidate",
                schema: "parties",
                table: "Parties");

            migrationBuilder.DropColumn(
                name: "IsCandidate",
                schema: "parties",
                table: "Parties");

            migrationBuilder.DropColumn(
                name: "WasCustomer",
                schema: "parties",
                table: "Parties");

            migrationBuilder.DropColumn(
                name: "WasSupplier",
                schema: "parties",
                table: "Parties");
        }
    }
}

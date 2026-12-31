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

            migrationBuilder.AddCheckConstraint(
                name: "CK_Parties_Candidate",
                schema: "parties",
                table: "Parties",
                sql: "NOT ([IsCandidate] = 1 AND [IsCustomer] = 1)");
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
        }
    }
}

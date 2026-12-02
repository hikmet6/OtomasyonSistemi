using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Parties.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class NameSearchKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Existing rows get an empty key here: SQL cannot run SearchText.Fold, so the module's startup
            // initializer folds them (SearchKeyBackfill). The title search key has no unique index, so empty keys never collide.
            migrationBuilder.AddColumn<string>(
                name: "TitleSearchKey",
                schema: "parties",
                table: "Parties",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateIndex(
                name: "IX_Parties_TitleSearchKey",
                schema: "parties",
                table: "Parties",
                column: "TitleSearchKey");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Parties_TitleSearchKey",
                schema: "parties",
                table: "Parties");

            migrationBuilder.DropColumn(
                name: "TitleSearchKey",
                schema: "parties",
                table: "Parties");
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Catalog.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddUnitAllowsFraction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Units that existed before the flag keep accepting fractions (issue 10, S4): nothing changes for them.
            migrationBuilder.AddColumn<bool>(
                name: "AllowsFraction",
                schema: "catalog",
                table: "Units",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "AllowsLotNumber",
                schema: "catalog",
                table: "Categories",
                type: "bit",
                nullable: false,
                defaultValue: false);

            // Categories that track the storage condition are the bearing ones (S2); they may take a lot number (S3).
            migrationBuilder.Sql("UPDATE catalog.Categories SET AllowsLotNumber = TracksStorageCondition;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AllowsFraction",
                schema: "catalog",
                table: "Units");

            migrationBuilder.DropColumn(
                name: "AllowsLotNumber",
                schema: "catalog",
                table: "Categories");
        }
    }
}

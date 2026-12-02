using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Catalog.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class NameSearchKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Existing rows get an empty key here: SQL cannot run SearchText.Fold, so the module's startup
            // initializer folds them (SearchKeyBackfill). The unique indexes skip the empty key until then.
            migrationBuilder.DropIndex(
                name: "IX_Units_CompanyId_Name",
                schema: "catalog",
                table: "Units");

            migrationBuilder.DropIndex(
                name: "IX_Brands_CompanyId_Name",
                schema: "catalog",
                table: "Brands");

            migrationBuilder.AddColumn<string>(
                name: "NameSearchKey",
                schema: "catalog",
                table: "Units",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "NameSearchKey",
                schema: "catalog",
                table: "Products",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "NameSearchKey",
                schema: "catalog",
                table: "Categories",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "NameSearchKey",
                schema: "catalog",
                table: "Brands",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateIndex(
                name: "IX_Units_CompanyId_NameSearchKey",
                schema: "catalog",
                table: "Units",
                columns: new[] { "CompanyId", "NameSearchKey" },
                unique: true,
                filter: "[NameSearchKey] <> N''");

            migrationBuilder.CreateIndex(
                name: "IX_Products_NameSearchKey",
                schema: "catalog",
                table: "Products",
                column: "NameSearchKey");

            migrationBuilder.CreateIndex(
                name: "IX_Categories_NameSearchKey",
                schema: "catalog",
                table: "Categories",
                column: "NameSearchKey");

            migrationBuilder.CreateIndex(
                name: "IX_Brands_CompanyId_NameSearchKey",
                schema: "catalog",
                table: "Brands",
                columns: new[] { "CompanyId", "NameSearchKey" },
                unique: true,
                filter: "[NameSearchKey] <> N''");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Units_CompanyId_NameSearchKey",
                schema: "catalog",
                table: "Units");

            migrationBuilder.DropIndex(
                name: "IX_Products_NameSearchKey",
                schema: "catalog",
                table: "Products");

            migrationBuilder.DropIndex(
                name: "IX_Categories_NameSearchKey",
                schema: "catalog",
                table: "Categories");

            migrationBuilder.DropIndex(
                name: "IX_Brands_CompanyId_NameSearchKey",
                schema: "catalog",
                table: "Brands");

            migrationBuilder.DropColumn(
                name: "NameSearchKey",
                schema: "catalog",
                table: "Units");

            migrationBuilder.DropColumn(
                name: "NameSearchKey",
                schema: "catalog",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "NameSearchKey",
                schema: "catalog",
                table: "Categories");

            migrationBuilder.DropColumn(
                name: "NameSearchKey",
                schema: "catalog",
                table: "Brands");

            migrationBuilder.CreateIndex(
                name: "IX_Units_CompanyId_Name",
                schema: "catalog",
                table: "Units",
                columns: new[] { "CompanyId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Brands_CompanyId_Name",
                schema: "catalog",
                table: "Brands",
                columns: new[] { "CompanyId", "Name" },
                unique: true);
        }
    }
}

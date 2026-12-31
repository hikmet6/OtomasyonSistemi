using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Inventory.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DefinitionRowVersions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                schema: "inventory",
                table: "StorageConditions",
                type: "rowversion",
                rowVersion: true,
                nullable: false,
                defaultValue: new byte[0]);

            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                schema: "inventory",
                table: "StockReasons",
                type: "rowversion",
                rowVersion: true,
                nullable: false,
                defaultValue: new byte[0]);

            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                schema: "inventory",
                table: "Bins",
                type: "binary(8)",
                fixedLength: true,
                maxLength: 8,
                nullable: false,
                defaultValueSql: "CAST(CRYPT_GEN_RANDOM(8) AS binary(8))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RowVersion",
                schema: "inventory",
                table: "StorageConditions");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                schema: "inventory",
                table: "StockReasons");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                schema: "inventory",
                table: "Bins");
        }
    }
}

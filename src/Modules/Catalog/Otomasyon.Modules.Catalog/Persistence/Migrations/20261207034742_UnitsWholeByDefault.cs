using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Catalog.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class UnitsWholeByDefault : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Issue 10 fix (S4): every unit is whole until the owner marks it fractional on Birimler (metre, kg, litre).
            // No stock existed when the flag came, so no fractional balance is left behind. The column keeps no default,
            // so a raw insert has to say what the unit is.
            migrationBuilder.Sql("UPDATE catalog.Units SET AllowsFraction = 0;");

            migrationBuilder.AlterColumn<bool>(
                name: "AllowsFraction",
                schema: "catalog",
                table: "Units",
                type: "bit",
                nullable: false,
                oldClrType: typeof(bool),
                oldType: "bit",
                oldDefaultValue: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<bool>(
                name: "AllowsFraction",
                schema: "catalog",
                table: "Units",
                type: "bit",
                nullable: false,
                defaultValue: true,
                oldClrType: typeof(bool),
                oldType: "bit");
        }
    }
}

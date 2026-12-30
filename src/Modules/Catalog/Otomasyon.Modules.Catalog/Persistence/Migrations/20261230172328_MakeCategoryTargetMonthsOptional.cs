using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Catalog.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MakeCategoryTargetMonthsOptional : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "TargetMonths",
                schema: "catalog",
                table: "Categories",
                type: "int",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int");

            // T2-12, R7: every category was given a 3 when it was opened, so a stored 3 cannot be told from a chosen one.
            // Empty means "from the category above, else 3": a number given higher up now reaches the categories below it.
            migrationBuilder.Sql("UPDATE catalog.Categories SET TargetMonths = NULL WHERE TargetMonths = 3;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The scaffolded default (0) is left out: it would read as "keep no stock", and the column had none before.
            migrationBuilder.Sql("UPDATE catalog.Categories SET TargetMonths = 3 WHERE TargetMonths IS NULL;");

            migrationBuilder.AlterColumn<int>(
                name: "TargetMonths",
                schema: "catalog",
                table: "Categories",
                type: "int",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);
        }
    }
}

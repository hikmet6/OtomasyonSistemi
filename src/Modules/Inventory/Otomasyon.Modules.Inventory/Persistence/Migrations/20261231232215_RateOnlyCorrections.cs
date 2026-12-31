using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Inventory.Persistence.Migrations
{
    /// <summary>
    /// A correction may write the exchange rate alone, without a price (ADR 0018). The rows that are there are prices and stay as they
    /// are: neither change writes into a row, so the trigger that keeps them is left on. The reporting views read the new column with
    /// the Reporting migration <c>ReadRateOnlyCorrections</c>, which runs after this one.
    /// </summary>
    public partial class RateOnlyCorrections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_SalePriceCorrections_Values",
                schema: "inventory",
                table: "SalePriceCorrections");

            migrationBuilder.AlterColumn<decimal>(
                name: "UnitPrice",
                schema: "inventory",
                table: "SalePriceCorrections",
                type: "decimal(22,8)",
                precision: 22,
                scale: 8,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(22,8)",
                oldPrecision: 22,
                oldScale: 8);

            migrationBuilder.AddColumn<bool>(
                name: "RateOnly",
                schema: "inventory",
                table: "SalePriceCorrections",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddCheckConstraint(
                name: "CK_SalePriceCorrections_Values",
                schema: "inventory",
                table: "SalePriceCorrections",
                sql: "[Sequence] > 0 AND (([RateOnly] = 0 AND [UnitPrice] IS NOT NULL AND [UnitPrice] >= 0) OR ([RateOnly] = 1 AND [UnitPrice] IS NULL)) AND ([EnteredFactor] IS NULL OR [EnteredFactor] > 0)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The version before would read such a row as a price, and the rate cannot be written over the price it belongs to.
            migrationBuilder.Sql(
                "IF EXISTS (SELECT 1 FROM [inventory].[SalePriceCorrections] WHERE [RateOnly] = 1) " +
                "THROW 50011, N'Satıştan sonra tek başına yazılmış kur var; bu sürümden geri dönülmez, yedekten dönün.', 1;");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SalePriceCorrections_Values",
                schema: "inventory",
                table: "SalePriceCorrections");

            migrationBuilder.DropColumn(
                name: "RateOnly",
                schema: "inventory",
                table: "SalePriceCorrections");

            // Without a default for the empty ones (there are none): EF would fill them with an UPDATE, which the trigger refuses.
            migrationBuilder.AlterColumn<decimal>(
                name: "UnitPrice",
                schema: "inventory",
                table: "SalePriceCorrections",
                type: "decimal(22,8)",
                precision: 22,
                scale: 8,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(22,8)",
                oldPrecision: 22,
                oldScale: 8,
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_SalePriceCorrections_Values",
                schema: "inventory",
                table: "SalePriceCorrections",
                sql: "[Sequence] > 0 AND [UnitPrice] >= 0 AND ([EnteredFactor] IS NULL OR [EnteredFactor] > 0)");
        }
    }
}

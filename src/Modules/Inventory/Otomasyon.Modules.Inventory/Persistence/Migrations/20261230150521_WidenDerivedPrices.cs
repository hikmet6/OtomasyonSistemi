using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Inventory.Persistence.Migrations
{
    /// <summary>
    /// Prices per base unit get eight decimals instead of four (ADR 0018): a box of 12 at 100 was kept as 8,3333, and 1.000 boxes
    /// came to 99.999,60. The four tables only take new rows; changing a column's type fires no trigger, writes no other value
    /// into a row (a wider type holds the old one exactly) and leaves the triggers on. The reporting views over these columns are
    /// refreshed by the Reporting migration <c>ReadDerivedPrices</c>, which runs after this one.
    /// </summary>
    public partial class WidenDerivedPrices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // A column under a check constraint cannot change its type.
            migrationBuilder.DropCheckConstraint(name: "CK_SalePriceCorrections_Values", schema: "inventory", table: "SalePriceCorrections");
            migrationBuilder.DropCheckConstraint(name: "CK_BatchCostCorrections_Values", schema: "inventory", table: "BatchCostCorrections");

            migrationBuilder.AlterColumn<decimal>(
                name: "UnitPrice",
                schema: "inventory",
                table: "StockMovementLines",
                type: "decimal(22,8)",
                precision: 22,
                scale: 8,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,4)",
                oldPrecision: 18,
                oldScale: 4,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "UnitPrice",
                schema: "inventory",
                table: "SalePriceCorrections",
                type: "decimal(22,8)",
                precision: 22,
                scale: 8,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,4)",
                oldPrecision: 18,
                oldScale: 4);

            migrationBuilder.AlterColumn<decimal>(
                name: "PreviousUnitPrice",
                schema: "inventory",
                table: "SalePriceCorrections",
                type: "decimal(22,8)",
                precision: 22,
                scale: 8,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,4)",
                oldPrecision: 18,
                oldScale: 4,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "UnitCost",
                schema: "inventory",
                table: "Batches",
                type: "decimal(22,8)",
                precision: 22,
                scale: 8,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,4)",
                oldPrecision: 18,
                oldScale: 4,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "UnitCost",
                schema: "inventory",
                table: "BatchCostCorrections",
                type: "decimal(22,8)",
                precision: 22,
                scale: 8,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,4)",
                oldPrecision: 18,
                oldScale: 4);

            migrationBuilder.AlterColumn<decimal>(
                name: "PreviousUnitCost",
                schema: "inventory",
                table: "BatchCostCorrections",
                type: "decimal(22,8)",
                precision: 22,
                scale: 8,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,4)",
                oldPrecision: 18,
                oldScale: 4,
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_SalePriceCorrections_Values", schema: "inventory", table: "SalePriceCorrections",
                sql: "[Sequence] > 0 AND [UnitPrice] >= 0 AND ([EnteredFactor] IS NULL OR [EnteredFactor] > 0)");
            migrationBuilder.AddCheckConstraint(
                name: "CK_BatchCostCorrections_Values", schema: "inventory", table: "BatchCostCorrections", sql: "[Sequence] > 0 AND [UnitCost] >= 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Four decimals would cut these prices, and a delivery sent again would no longer be known by its body.
            migrationBuilder.Sql(
                "IF EXISTS (SELECT 1 FROM [inventory].[StockMovementLines] WHERE [UnitPrice] <> ROUND([UnitPrice], 4)) " +
                "OR EXISTS (SELECT 1 FROM [inventory].[SalePriceCorrections] WHERE [UnitPrice] <> ROUND([UnitPrice], 4) OR [PreviousUnitPrice] <> ROUND([PreviousUnitPrice], 4)) " +
                "OR EXISTS (SELECT 1 FROM [inventory].[Batches] WHERE [UnitCost] <> ROUND([UnitCost], 4)) " +
                "OR EXISTS (SELECT 1 FROM [inventory].[BatchCostCorrections] WHERE [UnitCost] <> ROUND([UnitCost], 4) OR [PreviousUnitCost] <> ROUND([PreviousUnitCost], 4)) " +
                "THROW 50010, N'Dörtten çok ondalıklı birim fiyat var; bu sürümden geri dönülmez, yedekten dönün.', 1;");

            // A column under a check constraint cannot change its type.
            migrationBuilder.DropCheckConstraint(name: "CK_SalePriceCorrections_Values", schema: "inventory", table: "SalePriceCorrections");
            migrationBuilder.DropCheckConstraint(name: "CK_BatchCostCorrections_Values", schema: "inventory", table: "BatchCostCorrections");

            migrationBuilder.AlterColumn<decimal>(
                name: "UnitPrice",
                schema: "inventory",
                table: "StockMovementLines",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(22,8)",
                oldPrecision: 22,
                oldScale: 8,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "UnitPrice",
                schema: "inventory",
                table: "SalePriceCorrections",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(22,8)",
                oldPrecision: 22,
                oldScale: 8);

            migrationBuilder.AlterColumn<decimal>(
                name: "PreviousUnitPrice",
                schema: "inventory",
                table: "SalePriceCorrections",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(22,8)",
                oldPrecision: 22,
                oldScale: 8,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "UnitCost",
                schema: "inventory",
                table: "Batches",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(22,8)",
                oldPrecision: 22,
                oldScale: 8,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "UnitCost",
                schema: "inventory",
                table: "BatchCostCorrections",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(22,8)",
                oldPrecision: 22,
                oldScale: 8);

            migrationBuilder.AlterColumn<decimal>(
                name: "PreviousUnitCost",
                schema: "inventory",
                table: "BatchCostCorrections",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(22,8)",
                oldPrecision: 22,
                oldScale: 8,
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_SalePriceCorrections_Values", schema: "inventory", table: "SalePriceCorrections",
                sql: "[Sequence] > 0 AND [UnitPrice] >= 0 AND ([EnteredFactor] IS NULL OR [EnteredFactor] > 0)");
            migrationBuilder.AddCheckConstraint(
                name: "CK_BatchCostCorrections_Values", schema: "inventory", table: "BatchCostCorrections", sql: "[Sequence] > 0 AND [UnitCost] >= 0");
        }
    }
}

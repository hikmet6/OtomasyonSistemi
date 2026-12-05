using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Catalog.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class EquivalenceChangesAndCardToken : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // SQL Server cannot alter a rowversion column: the card's token is copied into a new column the card writer
            // sets (review 07 I1), so an editor opened before the upgrade can still save.
            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersionStamp",
                schema: "catalog",
                table: "Products",
                type: "binary(8)",
                fixedLength: true,
                maxLength: 8,
                nullable: false,
                defaultValueSql: "CAST(CRYPT_GEN_RANDOM(8) AS binary(8))");

            migrationBuilder.Sql("UPDATE [catalog].[Products] SET [RowVersionStamp] = CAST([RowVersion] AS binary(8));");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                schema: "catalog",
                table: "Products");

            migrationBuilder.RenameColumn(
                name: "RowVersionStamp",
                schema: "catalog",
                table: "Products",
                newName: "RowVersion");

            migrationBuilder.CreateTable(
                name: "EquivalenceChanges",
                schema: "catalog",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    CategoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    BrandId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ChangedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EquivalenceChanges", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EquivalenceChanges_Version",
                schema: "catalog",
                table: "EquivalenceChanges",
                column: "Version")
                .Annotation("SqlServer:Include", new[] { "CategoryId", "BrandId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EquivalenceChanges",
                schema: "catalog");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                schema: "catalog",
                table: "Products");

            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                schema: "catalog",
                table: "Products",
                type: "rowversion",
                rowVersion: true,
                nullable: false);
        }
    }
}

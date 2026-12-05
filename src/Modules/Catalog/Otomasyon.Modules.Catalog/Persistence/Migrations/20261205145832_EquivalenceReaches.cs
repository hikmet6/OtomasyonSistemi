using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Catalog.Persistence.Migrations
{
    /// <summary>
    /// Fix-round review N1: one reach row per (category, brand) pair holding the highest version, instead of one change
    /// row per raise. Each pair keeps the highest version of its old rows, so no pending card is lost.
    /// </summary>
    public partial class EquivalenceReaches : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "EquivalenceReaches",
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
                    table.PrimaryKey("PK_EquivalenceReaches", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EquivalenceReaches_CategoryId_BrandId",
                schema: "catalog",
                table: "EquivalenceReaches",
                columns: new[] { "CategoryId", "BrandId" },
                unique: true);

            migrationBuilder.Sql(
                "INSERT INTO [catalog].[EquivalenceReaches] ([Version], [CategoryId], [BrandId], [ChangedAt]) " +
                "SELECT MAX([Version]), [CategoryId], [BrandId], MAX([ChangedAt]) FROM [catalog].[EquivalenceChanges] GROUP BY [CategoryId], [BrandId]");

            migrationBuilder.DropTable(
                name: "EquivalenceChanges",
                schema: "catalog");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "EquivalenceChanges",
                schema: "catalog",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BrandId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CategoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ChangedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false)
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

            migrationBuilder.Sql(
                "INSERT INTO [catalog].[EquivalenceChanges] ([Version], [CategoryId], [BrandId], [ChangedAt]) " +
                "SELECT [Version], [CategoryId], [BrandId], [ChangedAt] FROM [catalog].[EquivalenceReaches]");

            migrationBuilder.DropTable(
                name: "EquivalenceReaches",
                schema: "catalog");
        }
    }
}

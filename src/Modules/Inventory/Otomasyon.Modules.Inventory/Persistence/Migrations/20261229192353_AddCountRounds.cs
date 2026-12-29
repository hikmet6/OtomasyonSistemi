using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Inventory.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCountRounds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence(
                name: "CountRoundCodes",
                schema: "inventory");

            // No cache: a restart of the server would skip the cached codes.
            migrationBuilder.Sql("ALTER SEQUENCE [inventory].[CountRoundCodes] NO CACHE;");

            migrationBuilder.CreateTable(
                name: "CountRounds",
                schema: "inventory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    BranchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Note = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ClosedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ClosedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CountRounds", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CountRoundShelves",
                schema: "inventory",
                columns: table => new
                {
                    RoundId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BinId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BinCode = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CountId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CountRoundShelves", x => new { x.RoundId, x.BinId });
                    table.ForeignKey(
                        name: "FK_CountRoundShelves_CountRounds_RoundId",
                        column: x => x.RoundId,
                        principalSchema: "inventory",
                        principalTable: "CountRounds",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CountRoundShelves_CountSessions_CountId",
                        column: x => x.CountId,
                        principalSchema: "inventory",
                        principalTable: "CountSessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CountRounds_BranchId_CreatedAt",
                schema: "inventory",
                table: "CountRounds",
                columns: new[] { "BranchId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CountRounds_CompanyId_Code",
                schema: "inventory",
                table: "CountRounds",
                columns: new[] { "CompanyId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CountRounds_OpenBranch",
                schema: "inventory",
                table: "CountRounds",
                column: "BranchId",
                unique: true,
                filter: "[ClosedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CountRoundShelves_CountId",
                schema: "inventory",
                table: "CountRoundShelves",
                column: "CountId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "IF EXISTS (SELECT 1 FROM [inventory].[CountRounds]) " +
                "THROW 50009, N'Tam sayım var; bu sürümden geri dönülmez, yedekten dönün.', 1;");

            migrationBuilder.DropTable(
                name: "CountRoundShelves",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "CountRounds",
                schema: "inventory");

            migrationBuilder.DropSequence(
                name: "CountRoundCodes",
                schema: "inventory");
        }
    }
}

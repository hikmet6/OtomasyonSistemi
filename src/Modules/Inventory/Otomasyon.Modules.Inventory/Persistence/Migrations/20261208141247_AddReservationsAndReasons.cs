using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Inventory.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddReservationsAndReasons : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence(
                name: "ReservationCodes",
                schema: "inventory");

            // Like the party codes: no cached block of numbers, so a restart leaves no jump in AYR- codes.
            migrationBuilder.Sql("ALTER SEQUENCE [inventory].[ReservationCodes] NO CACHE;");

            migrationBuilder.CreateTable(
                name: "Reservations",
                schema: "inventory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    BranchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PartyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExpiresAt = table.Column<DateOnly>(type: "date", nullable: false),
                    ClosedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Reservations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "StockReasons",
                schema: "inventory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    SearchKey = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    Scope = table.Column<byte>(type: "tinyint", nullable: false),
                    RequiresNote = table.Column<bool>(type: "bit", nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockReasons", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_PartyId_CreatedAt",
                schema: "inventory",
                table: "StockMovements",
                columns: new[] { "PartyId", "CreatedAt" },
                filter: "[PartyId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Reservations_BranchId_ClosedAt_ExpiresAt",
                schema: "inventory",
                table: "Reservations",
                columns: new[] { "BranchId", "ClosedAt", "ExpiresAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Reservations_CompanyId_Code",
                schema: "inventory",
                table: "Reservations",
                columns: new[] { "CompanyId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Reservations_PartyId_ClosedAt",
                schema: "inventory",
                table: "Reservations",
                columns: new[] { "PartyId", "ClosedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_StockReasons_CompanyId_Scope_SearchKey",
                schema: "inventory",
                table: "StockReasons",
                columns: new[] { "CompanyId", "Scope", "SearchKey" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Reservations",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "StockReasons",
                schema: "inventory");

            migrationBuilder.DropIndex(
                name: "IX_StockMovements_PartyId_CreatedAt",
                schema: "inventory",
                table: "StockMovements");

            migrationBuilder.DropSequence(
                name: "ReservationCodes",
                schema: "inventory");
        }
    }
}

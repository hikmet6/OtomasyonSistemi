using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Catalog.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddBeltProfiles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CodeScheme",
                schema: "catalog",
                table: "Categories",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "BeltProfiles",
                schema: "catalog",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CanonicalCode = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    Structure = table.Column<int>(type: "int", nullable: true),
                    TopWidthMm = table.Column<decimal>(type: "decimal(6,2)", precision: 6, scale: 2, nullable: true),
                    HeightMm = table.Column<decimal>(type: "decimal(6,2)", precision: 6, scale: 2, nullable: true),
                    DefaultLengthType = table.Column<int>(type: "int", nullable: true),
                    EffectiveOffsetMm = table.Column<decimal>(type: "decimal(7,2)", precision: 7, scale: 2, nullable: true),
                    OuterOffsetMm = table.Column<decimal>(type: "decimal(7,2)", precision: 7, scale: 2, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    Note = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BeltProfiles", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "BeltProfileEquivalences",
                schema: "catalog",
                columns: table => new
                {
                    ProfileAId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProfileBId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BeltProfileEquivalences", x => new { x.ProfileAId, x.ProfileBId });
                    table.CheckConstraint("CK_BeltProfileEquivalences_Ordered", "[ProfileAId] < [ProfileBId]");
                    table.ForeignKey(
                        name: "FK_BeltProfileEquivalences_BeltProfiles_ProfileAId",
                        column: x => x.ProfileAId,
                        principalSchema: "catalog",
                        principalTable: "BeltProfiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BeltProfileEquivalences_BeltProfiles_ProfileBId",
                        column: x => x.ProfileBId,
                        principalSchema: "catalog",
                        principalTable: "BeltProfiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BeltSpecs",
                schema: "catalog",
                columns: table => new
                {
                    BaseCodeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProfileId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReferenceLengthMm = table.Column<int>(type: "int", nullable: false),
                    RibCount = table.Column<int>(type: "int", nullable: true),
                    WidthMm = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BeltSpecs", x => x.BaseCodeId);
                    table.ForeignKey(
                        name: "FK_BeltSpecs_BaseCodes_BaseCodeId",
                        column: x => x.BaseCodeId,
                        principalSchema: "catalog",
                        principalTable: "BaseCodes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_BeltSpecs_BeltProfiles_ProfileId",
                        column: x => x.ProfileId,
                        principalSchema: "catalog",
                        principalTable: "BeltProfiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BeltProfileEquivalences_ProfileBId",
                schema: "catalog",
                table: "BeltProfileEquivalences",
                column: "ProfileBId");

            migrationBuilder.CreateIndex(
                name: "IX_BeltProfiles_CompanyId_CanonicalCode",
                schema: "catalog",
                table: "BeltProfiles",
                columns: new[] { "CompanyId", "CanonicalCode" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BeltSpecs_ProfileId_ReferenceLengthMm",
                schema: "catalog",
                table: "BeltSpecs",
                columns: new[] { "ProfileId", "ReferenceLengthMm" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BeltProfileEquivalences",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "BeltSpecs",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "BeltProfiles",
                schema: "catalog");

            migrationBuilder.DropColumn(
                name: "CodeScheme",
                schema: "catalog",
                table: "Categories");
        }
    }
}

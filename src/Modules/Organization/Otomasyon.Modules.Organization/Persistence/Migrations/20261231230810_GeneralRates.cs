using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Organization.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GeneralRates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "GeneralRates",
                schema: "org",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Currency = table.Column<string>(type: "char(3)", unicode: false, fixedLength: true, maxLength: 3, nullable: false),
                    Rate = table.Column<decimal>(type: "decimal(18,6)", precision: 18, scale: 6, nullable: false),
                    EnteredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    EnteredBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    IdempotencyKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GeneralRates", x => x.Id);
                    table.CheckConstraint("CK_GeneralRates_Values", "[Rate] > 0 AND [Currency] <> 'TRY'");
                    table.ForeignKey(
                        name: "FK_GeneralRates_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "org",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_GeneralRates_CompanyId_IdempotencyKey",
                schema: "org",
                table: "GeneralRates",
                columns: new[] { "CompanyId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GeneralRates_CompanyId_Currency_Id",
                schema: "org",
                table: "GeneralRates",
                columns: new[] { "CompanyId", "Currency", "Id" });

            // Who entered which rate and when stays: like the price corrections the rows are only ever added.
            // CREATE TRIGGER must be the first statement of its batch, hence EXEC.
            migrationBuilder.Sql(
                "EXEC(N'CREATE TRIGGER [org].[TR_GeneralRates_Immutable] ON [org].[GeneralRates] INSTEAD OF UPDATE, DELETE AS " +
                "BEGIN SET NOCOUNT ON; " +
                "THROW 50001, N''Genel kur değiştirilemez ve silinemez; yeni bir kur girin.'', 1; END');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS [org].[TR_GeneralRates_Immutable];");

            migrationBuilder.DropTable(
                name: "GeneralRates",
                schema: "org");
        }
    }
}

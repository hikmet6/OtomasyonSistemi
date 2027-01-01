using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Crm.Persistence.Migrations
{
    /// <summary>
    /// The discounts of a customer, and on a line of a quote where its discount came from. The trigger that keeps the lines of a sent
    /// revision as they are gets a version that names the two new columns; no row is written.
    /// </summary>
    public partial class CustomerDiscounts : Migration
    {
        // As in QuoteActions: every column but OrderProductId, a text by its bytes. One added later comes in with a new version again.
        private const string LineColumnsBefore =
            "[Id], [RevisionId], [LineNo], [MainLineId], [ProductId], CONVERT(varbinary(max), [Code]) AS [Code], " +
            "CONVERT(varbinary(max), [Description]) AS [Description], CONVERT(varbinary(max), [BrandName]) AS [BrandName], [Quantity], [UnitId], " +
            "CONVERT(varbinary(max), [UnitName]) AS [UnitName], [ListPrice], [DiscountPercent], [NetPrice], CONVERT(varbinary(max), [Currency]) AS [Currency], [VatRate], " +
            "CONVERT(varbinary(max), [DeliveryNote]) AS [DeliveryNote]";

        private const string LineColumns =
            LineColumnsBefore + ", [DiscountSource], CONVERT(varbinary(max), [DiscountSourceText]) AS [DiscountSourceText]";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "DiscountSource",
                schema: "crm",
                table: "QuoteLines",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "DiscountSourceText",
                schema: "crm",
                table: "QuoteLines",
                type: "nvarchar(150)",
                maxLength: 150,
                nullable: true);

            migrationBuilder.Sql(LineTrigger(LineColumns));

            migrationBuilder.CreateTable(
                name: "CustomerDiscounts",
                schema: "crm",
                columns: table => new
                {
                    PartyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GeneralPercent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerDiscounts", x => x.PartyId);
                    table.CheckConstraint("CK_CustomerDiscounts_Percent", "[GeneralPercent] BETWEEN 0 AND 100");
                });

            migrationBuilder.CreateTable(
                name: "CustomerDiscountExceptions",
                schema: "crm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PartyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BrandId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CategoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Percent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerDiscountExceptions", x => x.Id);
                    table.CheckConstraint("CK_CustomerDiscountExceptions_OneOf", "([BrandId] IS NULL AND [CategoryId] IS NOT NULL) OR ([BrandId] IS NOT NULL AND [CategoryId] IS NULL)");
                    table.CheckConstraint("CK_CustomerDiscountExceptions_Percent", "[Percent] BETWEEN 0 AND 100");
                    table.ForeignKey(
                        name: "FK_CustomerDiscountExceptions_CustomerDiscounts_PartyId",
                        column: x => x.PartyId,
                        principalSchema: "crm",
                        principalTable: "CustomerDiscounts",
                        principalColumn: "PartyId");
                });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerDiscountExceptions_PartyId_BrandId",
                schema: "crm",
                table: "CustomerDiscountExceptions",
                columns: new[] { "PartyId", "BrandId" },
                unique: true,
                filter: "[BrandId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerDiscountExceptions_PartyId_CategoryId",
                schema: "crm",
                table: "CustomerDiscountExceptions",
                columns: new[] { "PartyId", "CategoryId" },
                unique: true,
                filter: "[CategoryId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(LineTrigger(LineColumnsBefore));

            migrationBuilder.DropTable(
                name: "CustomerDiscountExceptions",
                schema: "crm");

            migrationBuilder.DropTable(
                name: "CustomerDiscounts",
                schema: "crm");

            migrationBuilder.DropColumn(
                name: "DiscountSource",
                schema: "crm",
                table: "QuoteLines");

            migrationBuilder.DropColumn(
                name: "DiscountSourceText",
                schema: "crm",
                table: "QuoteLines");
        }

        // CREATE TRIGGER must be the first statement of its batch, hence EXEC.
        private static string LineTrigger(string columns) =>
            "EXEC(N'CREATE OR ALTER TRIGGER [crm].[TR_QuoteLines_Sent] ON [crm].[QuoteLines] AFTER INSERT, UPDATE, DELETE AS " +
            "BEGIN SET NOCOUNT ON; IF EXISTS (SELECT 1 FROM (" +
            $"(SELECT {columns} FROM deleted EXCEPT SELECT {columns} FROM inserted) UNION ALL " +
            $"(SELECT {columns} FROM inserted EXCEPT SELECT {columns} FROM deleted)) changed " +
            "JOIN [crm].[QuoteRevisions] revision ON revision.[Id] = changed.[RevisionId] WHERE revision.[SentAt] IS NOT NULL) " +
            "THROW 50001, N''The lines of a sent revision cannot be changed or deleted.'', 1; END');";
    }
}

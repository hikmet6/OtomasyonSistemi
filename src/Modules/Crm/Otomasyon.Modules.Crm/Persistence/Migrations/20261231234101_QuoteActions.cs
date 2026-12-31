using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Crm.Persistence.Migrations
{
    /// <summary>
    /// The history of a quote keeps how it was closed and which request did what, and the database itself refuses a change of a
    /// revision that was sent (ADR 0030). Unlike the ledger's, these triggers run after the change: a draft is changed freely.
    /// </summary>
    public partial class QuoteActions : Migration
    {
        // A line of a sent revision may only change its OrderProductId, so every other column stands here; one added later comes in
        // with a new version of the trigger. A text is compared by its bytes: every collation passes over spaces at its end.
        private const string LineColumns =
            "[Id], [RevisionId], [LineNo], [MainLineId], [ProductId], CONVERT(varbinary(max), [Code]) AS [Code], " +
            "CONVERT(varbinary(max), [Description]) AS [Description], CONVERT(varbinary(max), [BrandName]) AS [BrandName], [Quantity], [UnitId], " +
            "CONVERT(varbinary(max), [UnitName]) AS [UnitName], [ListPrice], [DiscountPercent], [NetPrice], CONVERT(varbinary(max), [Currency]) AS [Currency], [VatRate], " +
            "CONVERT(varbinary(max), [DeliveryNote]) AS [DeliveryNote]";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CloseKind",
                schema: "crm",
                table: "QuoteEvents",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LossReason",
                schema: "crm",
                table: "QuoteEvents",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "RequestHash",
                schema: "crm",
                table: "QuoteEvents",
                type: "binary(32)",
                fixedLength: true,
                maxLength: 32,
                nullable: true);

            // CREATE TRIGGER must be the first statement of its batch, hence EXEC.
            migrationBuilder.Sql(
                "EXEC(N'CREATE TRIGGER [crm].[TR_QuoteRevisions_Sent] ON [crm].[QuoteRevisions] AFTER UPDATE, DELETE AS " +
                "BEGIN SET NOCOUNT ON; IF EXISTS (SELECT 1 FROM deleted WHERE [SentAt] IS NOT NULL) " +
                "THROW 50001, N''A sent revision of a quote cannot be changed or deleted.'', 1; END');");
            migrationBuilder.Sql(
                "EXEC(N'CREATE TRIGGER [crm].[TR_QuoteLines_Sent] ON [crm].[QuoteLines] AFTER INSERT, UPDATE, DELETE AS " +
                "BEGIN SET NOCOUNT ON; IF EXISTS (SELECT 1 FROM (" +
                $"(SELECT {LineColumns} FROM deleted EXCEPT SELECT {LineColumns} FROM inserted) UNION ALL " +
                $"(SELECT {LineColumns} FROM inserted EXCEPT SELECT {LineColumns} FROM deleted)) changed " +
                "JOIN [crm].[QuoteRevisions] revision ON revision.[Id] = changed.[RevisionId] WHERE revision.[SentAt] IS NOT NULL) " +
                "THROW 50001, N''The lines of a sent revision cannot be changed or deleted.'', 1; END');");
            migrationBuilder.Sql(
                "EXEC(N'CREATE TRIGGER [crm].[TR_QuoteEvents_Immutable] ON [crm].[QuoteEvents] INSTEAD OF UPDATE, DELETE AS " +
                "BEGIN SET NOCOUNT ON; THROW 50001, N''The history of a quote cannot be changed or deleted.'', 1; END');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS [crm].[TR_QuoteEvents_Immutable];");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS [crm].[TR_QuoteLines_Sent];");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS [crm].[TR_QuoteRevisions_Sent];");

            migrationBuilder.DropColumn(
                name: "CloseKind",
                schema: "crm",
                table: "QuoteEvents");

            migrationBuilder.DropColumn(
                name: "LossReason",
                schema: "crm",
                table: "QuoteEvents");

            migrationBuilder.DropColumn(
                name: "RequestHash",
                schema: "crm",
                table: "QuoteEvents");
        }
    }
}

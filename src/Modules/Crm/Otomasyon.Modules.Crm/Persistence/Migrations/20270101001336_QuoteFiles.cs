using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Crm.Persistence.Migrations
{
    /// <summary>The PDF of each sent revision (ADR 0031), which the database itself keeps from being changed or deleted.</summary>
    public partial class QuoteFiles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "QuoteFiles",
                schema: "crm",
                columns: table => new
                {
                    RevisionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Content = table.Column<byte[]>(type: "varbinary(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_QuoteFiles", x => x.RevisionId);
                    table.ForeignKey(
                        name: "FK_QuoteFiles_QuoteRevisions_RevisionId",
                        column: x => x.RevisionId,
                        principalSchema: "crm",
                        principalTable: "QuoteRevisions",
                        principalColumn: "Id");
                });

            // CREATE TRIGGER must be the first statement of its batch, hence EXEC.
            migrationBuilder.Sql(
                "EXEC(N'CREATE TRIGGER [crm].[TR_QuoteFiles_Immutable] ON [crm].[QuoteFiles] INSTEAD OF UPDATE, DELETE AS " +
                "BEGIN SET NOCOUNT ON; THROW 50001, N''The kept PDF of a sent revision cannot be changed or deleted.'', 1; END');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "QuoteFiles",
                schema: "crm");
        }
    }
}

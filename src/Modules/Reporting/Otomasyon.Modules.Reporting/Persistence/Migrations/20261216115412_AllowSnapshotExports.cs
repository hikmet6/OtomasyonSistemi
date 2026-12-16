using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Reporting.Persistence.Migrations
{
    /// <summary>
    /// Lets a report export read every page in one SNAPSHOT transaction (review 15, I-1): the file is the list as it stood
    /// when the export began, so a posting during the export neither repeats nor drops a row. Only the exports ask for it;
    /// every other read keeps the database's default isolation. ALTER DATABASE cannot run inside a transaction.
    /// </summary>
    public partial class AllowSnapshotExports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER DATABASE CURRENT SET ALLOW_SNAPSHOT_ISOLATION ON;", suppressTransaction: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER DATABASE CURRENT SET ALLOW_SNAPSHOT_ISOLATION OFF;", suppressTransaction: true);
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Parties.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PartyCodesNoCache : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // A cached sequence loses its cached numbers when SQL Server restarts, so codes would jump.
            // A cancelled insert can still leave a gap; only restarts no longer do.
            migrationBuilder.Sql("ALTER SEQUENCE [parties].[PartyCodes] NO CACHE;");

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER SEQUENCE [parties].[PartyCodes] CACHE;");

        }
    }
}

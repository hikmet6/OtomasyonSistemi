using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Jobs.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialJobs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "jobs");

            migrationBuilder.CreateTable(
                name: "JobRuns",
                schema: "jobs",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    JobKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Trigger = table.Column<byte>(type: "tinyint", nullable: false),
                    StartedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PlannedFor = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    StartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    FinishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Status = table.Column<byte>(type: "tinyint", nullable: false),
                    Count = table.Column<int>(type: "int", nullable: false),
                    Setting = table.Column<int>(type: "int", nullable: true),
                    Error = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JobRuns", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "JobSchedules",
                schema: "jobs",
                columns: table => new
                {
                    JobKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Enabled = table.Column<bool>(type: "bit", nullable: false),
                    Frequency = table.Column<byte>(type: "tinyint", nullable: false),
                    Weekday = table.Column<byte>(type: "tinyint", nullable: true),
                    DayOfMonth = table.Column<byte>(type: "tinyint", nullable: true),
                    TimeOfDay = table.Column<TimeOnly>(type: "time(0)", precision: 0, nullable: false),
                    Setting = table.Column<int>(type: "int", nullable: true),
                    NextRunAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "binary(8)", fixedLength: true, maxLength: 8, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JobSchedules", x => x.JobKey);
                    table.CheckConstraint("CK_JobSchedules_DayOfMonth", "([Frequency] = 3 AND [DayOfMonth] IS NOT NULL AND [DayOfMonth] BETWEEN 1 AND 28) OR ([Frequency] <> 3 AND [DayOfMonth] IS NULL)");
                    table.CheckConstraint("CK_JobSchedules_Weekday", "([Frequency] = 2 AND [Weekday] IS NOT NULL AND [Weekday] <= 6) OR ([Frequency] <> 2 AND [Weekday] IS NULL)");
                });

            migrationBuilder.CreateIndex(
                name: "IX_JobRuns_JobKey_Id",
                schema: "jobs",
                table: "JobRuns",
                columns: new[] { "JobKey", "Id" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "IX_JobRuns_Running",
                schema: "jobs",
                table: "JobRuns",
                column: "JobKey",
                unique: true,
                filter: "[Status] = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "JobRuns",
                schema: "jobs");

            migrationBuilder.DropTable(
                name: "JobSchedules",
                schema: "jobs");
        }
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Jobs.Contracts;
using Otomasyon.Modules.Jobs.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>What the database itself holds the scheduled jobs to (T2-14, R6), and the migration, which only adds and drops their two tables.</summary>
public sealed class JobStorageTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static JobRun Run(string key, JobRunStatus status) =>
        new() { JobKey = key, Trigger = JobRunTrigger.Manual, StartedAt = DateTimeOffset.UtcNow, Status = status };

    private async Task<string?> SaveAsync(params object[] rows)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JobsDbContext>();
        db.AddRange(rows);
        try
        {
            await db.SaveChangesAsync(Ct);
            return null;
        }
        catch (DbUpdateException exception)
        {
            return exception.InnerException!.Message;
        }
    }

    [Fact]
    public async Task Only_one_running_row_per_job()
    {
        Assert.Null(await SaveAsync(
            Run("a", JobRunStatus.Running), Run("a", JobRunStatus.Succeeded), Run("a", JobRunStatus.Interrupted), Run("a", JobRunStatus.Interrupted),
            Run("b", JobRunStatus.Running)));

        Assert.Contains(JobsDbContext.RunningIndex, await SaveAsync(Run("a", JobRunStatus.Running)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(JobFrequency.Daily, null, null, true)]
    [InlineData(JobFrequency.Daily, DayOfWeek.Monday, null, false)]
    [InlineData(JobFrequency.Daily, null, 1, false)]
    [InlineData(JobFrequency.Weekly, DayOfWeek.Sunday, null, true)]
    [InlineData(JobFrequency.Weekly, null, null, false)]
    [InlineData(JobFrequency.Monthly, null, 28, true)]
    [InlineData(JobFrequency.Monthly, null, 29, false)]
    [InlineData(JobFrequency.Monthly, null, null, false)]
    public async Task A_schedule_names_the_day_its_frequency_needs(JobFrequency frequency, DayOfWeek? weekday, int? dayOfMonth, bool accepted)
    {
        var refusal = await SaveAsync(new JobSchedule
        {
            JobKey = Guid.NewGuid().ToString("N"), Frequency = frequency, Weekday = weekday, DayOfMonth = dayOfMonth, TimeOfDay = new TimeOnly(3, 0),
        });

        Assert.Equal(accepted, refusal is null);
        Assert.True(accepted || refusal!.Contains("CK_JobSchedules_", StringComparison.Ordinal), refusal);
    }

    [Fact]
    public async Task The_migration_touches_only_jobs_and_goes_back()
    {
        await using var own = new OtomasyonApiFactory();
        await using var scope = own.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JobsDbContext>();
        var migrator = db.GetService<IMigrator>();
        var others = await OthersAsync(db);
        Assert.NotEmpty(others);
        Assert.Equal(["JobRuns", "JobSchedules"], await TablesAsync(db));

        await migrator.MigrateAsync(Migration.InitialDatabase, Ct);
        Assert.Empty(await TablesAsync(db));
        Assert.Equal(others, await OthersAsync(db));

        await migrator.MigrateAsync(cancellationToken: Ct);
        Assert.Equal(["JobRuns", "JobSchedules"], await TablesAsync(db));
        Assert.Equal(others, await OthersAsync(db));
    }

    private static Task<List<string>> TablesAsync(JobsDbContext db) =>
        db.Database.SqlQuery<string>(
            $"SELECT name AS Value FROM sys.tables WHERE SCHEMA_NAME(schema_id) = 'jobs' AND name <> '__EFMigrationsHistory' ORDER BY name").ToListAsync(Ct);

    /// <summary>Every object outside the schema with the time it was last changed.</summary>
    private static Task<List<string>> OthersAsync(JobsDbContext db) =>
        db.Database.SqlQuery<string>(
            $"SELECT CONCAT(SCHEMA_NAME(schema_id), '.', name, ' ', CONVERT(varchar(30), modify_date, 126)) AS Value FROM sys.objects WHERE is_ms_shipped = 0 AND SCHEMA_NAME(schema_id) <> 'jobs' ORDER BY object_id").ToListAsync(Ct);
}

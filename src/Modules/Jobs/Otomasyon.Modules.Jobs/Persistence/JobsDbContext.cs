using Microsoft.EntityFrameworkCore;

namespace Otomasyon.Modules.Jobs.Persistence;

internal sealed class JobsDbContext(DbContextOptions<JobsDbContext> options) : DbContext(options)
{
    public const string Schema = "jobs";
    public const string RunningIndex = "IX_JobRuns_Running";

    public DbSet<JobSchedule> Schedules => Set<JobSchedule>();

    public DbSet<JobRun> Runs => Set<JobRun>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.HasDefaultSchema(Schema);

        builder.Entity<JobSchedule>(schedule =>
        {
            schedule.ToTable("JobSchedules", table =>
            {
                table.HasCheckConstraint(
                    "CK_JobSchedules_Weekday",
                    "([Frequency] = 2 AND [Weekday] IS NOT NULL AND [Weekday] <= 6) OR ([Frequency] <> 2 AND [Weekday] IS NULL)");
                table.HasCheckConstraint(
                    "CK_JobSchedules_DayOfMonth",
                    "([Frequency] = 3 AND [DayOfMonth] IS NOT NULL AND [DayOfMonth] BETWEEN 1 AND 28) OR ([Frequency] <> 3 AND [DayOfMonth] IS NULL)");
            });
            schedule.HasKey(s => s.JobKey);
            schedule.Property(s => s.JobKey).HasMaxLength(JobSchedule.KeyLength);
            schedule.Property(s => s.Frequency).HasConversion<byte>();
            schedule.Property(s => s.Weekday).HasConversion<byte?>();
            schedule.Property(s => s.DayOfMonth).HasConversion<byte?>();
            schedule.Property(s => s.TimeOfDay).HasPrecision(0);
            schedule.Property(s => s.RowVersion).IsConcurrencyToken().HasMaxLength(JobSchedule.RowVersionLength).IsFixedLength();
        });

        builder.Entity<JobRun>(run =>
        {
            run.ToTable("JobRuns");
            run.HasKey(r => r.Id);
            run.Property(r => r.JobKey).HasMaxLength(JobSchedule.KeyLength).IsRequired();
            run.Property(r => r.Trigger).HasConversion<byte>();
            run.Property(r => r.Status).HasConversion<byte>();
            run.Property(r => r.Error).HasMaxLength(JobRun.ErrorLength);
            run.HasIndex(r => new { r.JobKey, r.Id }).IsDescending(false, true);

            // The second guard behind the lock: the database itself holds a job to one running row.
            run.HasIndex(r => r.JobKey).IsUnique().HasFilter("[Status] = 1").HasDatabaseName(RunningIndex);
        });
    }
}

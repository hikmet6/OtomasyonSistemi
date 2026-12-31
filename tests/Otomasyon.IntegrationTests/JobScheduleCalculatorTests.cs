using Otomasyon.Modules.Jobs;
using Otomasyon.Modules.Jobs.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>When a scheduled job runs next (T2-14, R4): pure. Expected instants are written in UTC, three hours behind Istanbul.</summary>
public sealed class JobScheduleCalculatorTests
{
    private static readonly TimeOnly Three = new(3, 0);

    private static DateTimeOffset Utc(int year, int month, int day, int hour, int minute = 0) => new(year, month, day, hour, minute, 0, TimeSpan.Zero);

    private static DateTimeOffset Daily(TimeOnly time, DateTimeOffset after) => ScheduleCalculator.Next(JobFrequency.Daily, null, null, time, after);

    private static DateTimeOffset Weekly(DayOfWeek day, DateTimeOffset after) => ScheduleCalculator.Next(JobFrequency.Weekly, day, null, Three, after);

    private static DateTimeOffset Monthly(int day, DateTimeOffset after) => ScheduleCalculator.Next(JobFrequency.Monthly, null, day, Three, after);

    [Fact]
    public void Daily_before_and_after_the_hour()
    {
        Assert.Equal(Utc(2027, 1, 10, 0), Daily(Three, Utc(2027, 1, 9, 23, 59)));
        Assert.Equal(Utc(2027, 1, 11, 0), Daily(Three, Utc(2027, 1, 10, 0, 1)));
        Assert.Equal(Utc(2027, 1, 1, 0), Daily(Three, Utc(2026, 12, 31, 12)));
    }

    [Fact]
    public void Weekly_wraps_the_week()
    {
        // 10 January 2027 is a Sunday.
        Assert.Equal(Utc(2027, 1, 11, 0), Weekly(DayOfWeek.Monday, Utc(2027, 1, 10, 12)));
        Assert.Equal(Utc(2027, 1, 16, 0), Weekly(DayOfWeek.Saturday, Utc(2027, 1, 10, 12)));
        Assert.Equal(Utc(2027, 1, 17, 0), Weekly(DayOfWeek.Sunday, Utc(2027, 1, 10, 12)));
        Assert.Equal(Utc(2027, 1, 10, 0), Weekly(DayOfWeek.Sunday, Utc(2027, 1, 9, 23)));
    }

    [Fact]
    public void Monthly_day_28_crosses_month_and_year_end()
    {
        Assert.Equal(Utc(2027, 2, 28, 0), Monthly(28, Utc(2027, 1, 28, 0, 1)));
        Assert.Equal(Utc(2027, 1, 28, 0), Monthly(28, Utc(2026, 12, 29, 0)));
        Assert.Equal(Utc(2027, 3, 1, 0), Monthly(1, Utc(2027, 2, 28, 12)));
    }

    [Fact]
    public void The_result_is_strictly_later_than_now()
    {
        var at = Utc(2027, 2, 28, 0); // a Sunday

        Assert.Equal(at.AddDays(1), Daily(Three, at));
        Assert.Equal(at.AddDays(7), Weekly(DayOfWeek.Sunday, at));
        Assert.Equal(at.AddMonths(1), Monthly(28, at));
        Assert.Equal(at, Daily(Three, at.AddTicks(-1)));
    }

    [Fact]
    public void The_hour_is_Istanbul_time()
    {
        // 22:30 UTC is already the next day in Istanbul.
        var next = Daily(new TimeOnly(1, 45), Utc(2027, 6, 30, 22, 30));

        Assert.Equal(Utc(2027, 6, 30, 22, 45), next);
        Assert.Equal(TimeSpan.Zero, next.Offset);
        // Before 2016 the summer offset was the same and the winter one two hours: the zone decides, not a fixed +3.
        Assert.Equal(Utc(2015, 1, 15, 1), Daily(Three, Utc(2015, 1, 14, 12)));
    }
}

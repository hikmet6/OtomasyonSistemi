using Otomasyon.Modules.Jobs.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Jobs;

/// <summary>When a schedule comes round next (T2-14, R4): its day and hour are Istanbul's, the answer is in UTC.</summary>
internal static class ScheduleCalculator
{
    /// <summary>The first occurrence strictly after <paramref name="after"/>.</summary>
    public static DateTimeOffset Next(JobFrequency frequency, DayOfWeek? weekday, int? dayOfMonth, TimeOnly time, DateTimeOffset after)
    {
        var today = IstanbulTime.DayOf(after);
        var day = frequency switch
        {
            JobFrequency.Daily => today,
            JobFrequency.Weekly => today.AddDays((weekday!.Value - today.DayOfWeek + 7) % 7),
            JobFrequency.Monthly => new DateOnly(today.Year, today.Month, dayOfMonth!.Value),
            _ => throw new ArgumentOutOfRangeException(nameof(frequency), frequency, null),
        };

        while (InstantOf(day, time) <= after)
        {
            day = frequency switch
            {
                JobFrequency.Daily => day.AddDays(1),
                JobFrequency.Weekly => day.AddDays(7),
                _ => day.AddMonths(1),
            };
        }

        return InstantOf(day, time);
    }

    private static DateTimeOffset InstantOf(DateOnly day, TimeOnly time)
    {
        var local = day.ToDateTime(time);
        return new DateTimeOffset(local, IstanbulTime.Zone.GetUtcOffset(local)).ToUniversalTime();
    }
}

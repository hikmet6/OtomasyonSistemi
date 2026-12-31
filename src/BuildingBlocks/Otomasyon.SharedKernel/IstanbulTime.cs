namespace Otomasyon.SharedKernel;

/// <summary>
/// The business's clock: the server runs in UTC (ADR 0006), the screens and the Excel files show Istanbul time, and the
/// business's day turns at local midnight there.
/// </summary>
public static class IstanbulTime
{
    public static readonly TimeZoneInfo Zone = Find();

    /// <summary>The same instant with the Istanbul offset.</summary>
    public static DateTimeOffset Of(DateTimeOffset instant) => TimeZoneInfo.ConvertTime(instant, Zone);

    /// <summary>The Istanbul calendar day of an instant.</summary>
    public static DateOnly DayOf(DateTimeOffset instant) => DateOnly.FromDateTime(Of(instant).DateTime);

    /// <summary>The instant the day starts in Istanbul (local midnight).</summary>
    public static DateTimeOffset StartOf(DateOnly day) => At(day, TimeOnly.MinValue);

    /// <summary>The instant an Istanbul clock shows this day and time, with the Istanbul offset.</summary>
    public static DateTimeOffset At(DateOnly day, TimeOnly time)
    {
        var local = day.ToDateTime(time);
        return new DateTimeOffset(local, Zone.GetUtcOffset(local));
    }

    private static TimeZoneInfo Find()
    {
        foreach (var id in new[] { "Europe/Istanbul", "Turkey Standard Time" })
        {
            if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone))
            {
                return zone;
            }
        }

        return TimeZoneInfo.CreateCustomTimeZone("Europe/Istanbul", TimeSpan.FromHours(3), "Istanbul", "Istanbul");
    }
}

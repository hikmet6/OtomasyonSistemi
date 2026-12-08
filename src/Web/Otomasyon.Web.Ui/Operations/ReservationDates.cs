using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Web.Ui.Operations;

/// <summary>
/// The days a reservation's date pickers offer, counted as the server counts them: "today" is the day in Istanbul, not
/// the device's (review 11 fix round, R5), and Süre uzat never suggests a day it cannot send (R4).
/// </summary>
public static class ReservationDates
{
    private static readonly TimeSpan TurkeyOffset = TimeSpan.FromHours(3);

    /// <summary>Today in Istanbul at <paramref name="now"/>; Turkey keeps UTC+3 all year, used when the zone is unknown.</summary>
    public static DateOnly Today(DateTimeOffset now)
    {
        TimeSpan offset;
        try
        {
            offset = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul").GetUtcOffset(now);
        }
        catch (TimeZoneNotFoundException)
        {
            offset = TurkeyOffset;
        }

        return DateOnly.FromDateTime(now.ToOffset(offset).DateTime);
    }

    /// <summary>The latest last day a reservation may open with: the default week, or a year for one who may extend.</summary>
    public static DateOnly LatestOpen(DateOnly today, bool mayExtend) =>
        today.AddDays(mayExtend ? ReservationLimits.MaxDays : ReservationLimits.DefaultDays);

    /// <summary>The default last day of a new reservation.</summary>
    public static DateOnly DefaultOpen(DateOnly today) => today.AddDays(ReservationLimits.DefaultDays);

    /// <summary>
    /// What Süre uzat offers for a reservation whose last day is <paramref name="current"/>: the earliest day (the day after
    /// it, never a day gone), the latest (a year from today), and the suggested day (a week later, within the latest).
    /// Null when no day is left to choose (the last day is already a year ahead).
    /// </summary>
    public static (DateOnly Earliest, DateOnly Latest, DateOnly Suggested)? Extension(DateOnly current, DateOnly today)
    {
        var earliest = current < today ? today : current.AddDays(1);
        var latest = today.AddDays(ReservationLimits.MaxDays);
        if (earliest > latest)
        {
            return null;
        }

        var suggested = (current < today ? today : current).AddDays(ReservationLimits.DefaultDays);
        return (earliest, latest, suggested > latest ? latest : suggested);
    }

    /// <summary>A day as the date pickers take it.</summary>
    public static DateTime Picker(DateOnly day) => day.ToDateTime(TimeOnly.MinValue);
}

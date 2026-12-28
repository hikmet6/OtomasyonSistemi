using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>The calendar day in Istanbul: the server runs in UTC, and the business's day turns at local midnight.</summary>
internal static class IstanbulDate
{
    /// <summary>The days a report may be asked for, as the Reporting module's reports have them.</summary>
    public static readonly DateOnly FirstDay = new(2000, 1, 1);

    public static readonly DateOnly LastDay = new(2100, 12, 31);

    public static readonly TimeZoneInfo Zone = IstanbulTime.Zone;

    public static DateOnly Of(DateTimeOffset instant) => IstanbulTime.DayOf(instant);

    public static DateOnly Today(TimeProvider clock) => Of(clock.GetUtcNow());

    /// <summary>
    /// What is wrong with the days a report is asked for, on the box it is wrong in; null when nothing is. The edges of the
    /// calendar have no instant in Istanbul or no day after them, so they are refused before <see cref="StartOf"/>.
    /// </summary>
    public static OperationProblem? CheckRange(DateOnly? from, DateOnly? to) =>
        Outside(from) ? OperationProblem.Invalid("from", RangeMessage)
        : Outside(to) ? OperationProblem.Invalid("to", RangeMessage)
        : from > to ? OperationProblem.Invalid("to", "Bitiş tarihi başlangıçtan önce olamaz.")
        : null;

    private const string RangeMessage = "Tarih 01.01.2000 ile 31.12.2100 arasında olmalı.";

    private static bool Outside(DateOnly? day) => day < FirstDay || day > LastDay;

    /// <summary>The instant the day starts in Istanbul (local midnight).</summary>
    public static DateTimeOffset StartOf(DateOnly day)
    {
        var midnight = day.ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(midnight, Zone.GetUtcOffset(midnight));
    }
}

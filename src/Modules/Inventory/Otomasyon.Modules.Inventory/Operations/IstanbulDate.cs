using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>The calendar day in Istanbul: the server runs in UTC, and the business's day turns at local midnight.</summary>
internal static class IstanbulDate
{
    public static readonly TimeZoneInfo Zone = IstanbulTime.Zone;

    public static DateOnly Of(DateTimeOffset instant) => IstanbulTime.DayOf(instant);

    public static DateOnly Today(TimeProvider clock) => Of(clock.GetUtcNow());

    /// <summary>The instant the day starts in Istanbul (local midnight).</summary>
    public static DateTimeOffset StartOf(DateOnly day)
    {
        var midnight = day.ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(midnight, Zone.GetUtcOffset(midnight));
    }
}

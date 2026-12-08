namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>The calendar day in Istanbul: the server runs in UTC, and the business's day turns at local midnight.</summary>
internal static class IstanbulDate
{
    public static readonly TimeZoneInfo Zone = Find();

    public static DateOnly Of(DateTimeOffset instant) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, Zone).DateTime);

    public static DateOnly Today(TimeProvider clock) => Of(clock.GetUtcNow());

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

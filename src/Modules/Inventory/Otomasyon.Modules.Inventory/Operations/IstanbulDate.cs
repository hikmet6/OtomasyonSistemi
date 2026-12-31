using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>The calendar day in Istanbul: the server runs in UTC, and the business's day turns at local midnight.</summary>
internal static class IstanbulDate
{
    public static DateOnly Of(DateTimeOffset instant) => IstanbulTime.DayOf(instant);

    public static DateOnly Today(TimeProvider clock) => Of(clock.GetUtcNow());

    /// <summary>
    /// What is wrong with the days a report is asked for (<see cref="ReportDays"/>, as in the Reporting module's reports), on
    /// the box it is wrong in; null when nothing is.
    /// </summary>
    public static OperationProblem? CheckRange(DateOnly? from, DateOnly? to) =>
        ReportDays.Outside(from) ? OperationProblem.Invalid("from", ReportDays.RangeMessage)
        : ReportDays.Outside(to) ? OperationProblem.Invalid("to", ReportDays.RangeMessage)
        : from > to ? OperationProblem.Invalid("to", ReportDays.BackwardsMessage)
        : null;

    /// <summary>The instant the day starts in Istanbul (local midnight).</summary>
    public static DateTimeOffset StartOf(DateOnly day) => IstanbulTime.StartOf(day);
}

using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Web.Ui.Operations;

/// <summary>The pure steps of the counting screens (issue 12): the next shelf to count and the condition a line starts with.</summary>
public static class CountFlow
{
    /// <summary>
    /// "Sonraki raf": the first shelf after <paramref name="currentCode"/> in the warehouse's walking order (natural: AA2
    /// before AA10) that no count holds; from the start of the list when none is after it. Null when every shelf is taken.
    /// </summary>
    public static UncountedBin? NextShelf(IReadOnlyList<UncountedBin> shelves, string? currentCode)
    {
        var free = shelves.Where(s => s.OpenCountCode is null && !string.Equals(s.Code, currentCode, StringComparison.OrdinalIgnoreCase))
            .OrderBy(s => s.Code, NaturalCode.Comparer)
            .ToList();
        return currentCode is null
            ? free.FirstOrDefault()
            : free.FirstOrDefault(s => NaturalCode.Compare(s.Code, currentCode) > 0) ?? free.FirstOrDefault();
    }

    /// <summary>The conditions a counted line may take: the active ones, by priority.</summary>
    public static IReadOnlyList<StorageConditionInfo> Conditions(IEnumerable<StorageConditionInfo> conditions) =>
        [.. conditions.Where(c => c.IsActive).OrderBy(c => c.Priority).ThenBy(c => c.Name, StringComparer.Ordinal)];

    /// <summary>The condition a tracked card's line starts with: the company's default (Kutulu), else the first active one.</summary>
    public static Guid? DefaultCondition(IEnumerable<StorageConditionInfo> conditions)
    {
        var active = Conditions(conditions);
        return (active.FirstOrDefault(c => c.IsDefault) ?? active.FirstOrDefault(c => !c.IsUnspecified) ?? active.FirstOrDefault())?.Id;
    }

    /// <summary>A quantity in base units: the entered quantity times the factor of its unit (1 for the base unit).</summary>
    public static decimal ToBase(ProductStockForm product, decimal quantity, Guid? unitId) =>
        unitId is { } unit && unit != product.BaseUnitId && product.Units.FirstOrDefault(u => u.UnitId == unit) is { } extra
            ? quantity * extra.Factor
            : quantity;

    /// <summary>The unit's name as the line shows it.</summary>
    public static string UnitName(ProductStockForm product, Guid? unitId) =>
        unitId is { } unit && unit != product.BaseUnitId && product.Units.FirstOrDefault(u => u.UnitId == unit) is { } extra
            ? extra.Name
            : product.BaseUnitName;
}

/// <summary>One line of the counting sheet: as the server holds it, or sent and not yet answered (<see cref="Pending"/>).</summary>
public sealed record CountSheetLine(
    Guid LineId,
    Guid ProductId,
    string InternalCode,
    string Designation,
    Guid? ConditionId,
    string? ConditionName,
    decimal Quantity,
    string UnitName,
    decimal BaseQuantity,
    string BaseUnitName,
    bool Pending,
    string? Error = null,
    CountLineInput? Input = null);

/// <summary>
/// The counting screen's list (issue 12): the lines the server holds, newest first, and above them the lines sent and not
/// yet answered. A line keeps its client id until the server has it, so sending it again after a lost answer writes it
/// once (the API answers a repeated id with the line it already has).
/// </summary>
public sealed class CountSheet
{
    private readonly List<CountSheetLine> pending = [];
    private List<CountSheetLine> stored = [];

    /// <summary>Pending lines first (newest on top), then the stored ones as the server orders them (newest first).</summary>
    public IReadOnlyList<CountSheetLine> Lines => [.. pending.AsEnumerable().Reverse(), .. stored];

    /// <summary>The lines the server holds: what "Sayımı bitir" sends.</summary>
    public int StoredCount => stored.Count;

    /// <summary>Lines not yet written (on their way or refused).</summary>
    public IReadOnlyList<CountSheetLine> Unsent => pending;

    /// <summary>Makes a line for the product counted and puts it on top as pending; send its <see cref="CountSheetLine.Input"/>.</summary>
    public CountSheetLine Add(ProductStockForm product, decimal quantity, Guid? unitId, Guid? conditionId, string? conditionName)
    {
        foreach (var unit in product.Units)
        {
            KnownUnits[unit.UnitId] = unit.Name;
        }

        var lineId = Guid.CreateVersion7();
        var line = new CountSheetLine(
            lineId, product.ProductId, product.InternalCode, product.Designation,
            product.TracksStorageCondition ? conditionId : null, product.TracksStorageCondition ? conditionName : null,
            quantity, CountFlow.UnitName(product, unitId), CountFlow.ToBase(product, quantity, unitId), product.BaseUnitName, true,
            Input: new CountLineInput(lineId, product.ProductId, quantity, unitId == product.BaseUnitId ? null : unitId,
                product.TracksStorageCondition ? conditionId : null));
        pending.Add(line);
        return line;
    }

    /// <summary>The server's lines; a pending line the server now has leaves the pending list.</summary>
    public void Load(CountDetail detail)
    {
        stored = [.. detail.Lines.Select(l =>
        {
            // The line as it was entered when its unit is known here (the base unit, or one of a card chosen on this screen).
            var name = l.EnteredUnitId is not { } unit || unit == l.BaseUnitId ? l.BaseUnitName : KnownUnits.GetValueOrDefault(unit);
            return new CountSheetLine(
                l.LineId, l.ProductId, l.InternalCode, l.Designation, l.ConditionId, l.ConditionName,
                name is null ? l.Quantity : l.EnteredQuantity ?? l.Quantity, name ?? l.BaseUnitName, l.Quantity, l.BaseUnitName, false);
        })];
        var held = stored.Select(l => l.LineId).ToHashSet();
        pending.RemoveAll(l => held.Contains(l.LineId));
    }

    /// <summary>A pending line the server refused: it stays with the message, to be corrected or removed.</summary>
    public void Refused(Guid lineId, string error)
    {
        var index = pending.FindIndex(l => l.LineId == lineId);
        if (index >= 0)
        {
            pending[index] = pending[index] with { Error = error };
        }
    }

    /// <summary>Takes a pending line off the sheet (the user gave up on it); stored lines go through the API.</summary>
    public void Drop(Guid lineId) => pending.RemoveAll(l => l.LineId == lineId);

    /// <summary>
    /// How much of a product (and condition) the sheet holds in base units, when it holds more than one line of it (the
    /// same product counted twice is two lines and they add up); null for a single line.
    /// </summary>
    public decimal? TotalOf(Guid productId, Guid? conditionId)
    {
        // An untracked card's pending line has no condition, its stored line the unspecified one: they are the same key.
        var lines = Lines.Where(l => l.ProductId == productId && (l.ConditionId == conditionId || l.ConditionId is null || conditionId is null) && l.Error is null).ToList();
        return lines.Count > 1 ? lines.Sum(l => l.BaseQuantity) : null;
    }

    /// <summary>The names of the units the sheet has seen (from the cards chosen on this screen), for lines entered in another unit.</summary>
    public Dictionary<Guid, string> KnownUnits { get; } = [];
}

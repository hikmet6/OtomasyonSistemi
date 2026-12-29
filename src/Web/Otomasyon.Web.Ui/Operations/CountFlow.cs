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

    /// <summary>
    /// "Sonraki onay" without a full count: the count that was begun first after <paramref name="current"/>, from the oldest when none
    /// was, so that one left undecided does not come back at once; never the current one.
    /// </summary>
    public static CountListItem? NextWaiting(IEnumerable<CountListItem> waiting, CountListItem current)
    {
        var others = waiting.Where(c => c.Id != current.Id).OrderBy(c => c.StartedAt).ThenBy(c => c.Code, StringComparer.Ordinal).ToList();
        return others.FirstOrDefault(c => c.StartedAt > current.StartedAt || (c.StartedAt == current.StartedAt && string.CompareOrdinal(c.Code, current.Code) > 0)) ?? others.FirstOrDefault();
    }

    /// <summary>
    /// Whether "Ekle" (or Enter in the quantity box) may put a line on the sheet: a card is chosen and a quantity above zero
    /// is entered. Adding clears both at once, so a second press before the answer adds nothing.
    /// </summary>
    public static bool CanAdd(ProductStockForm? product, decimal? quantity) => product is not null && quantity is > 0;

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
    CountLineInput? Input = null,
    CountLineInfo? Stored = null);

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

    /// <summary>The requests that answer with the count, numbered in the order they were sent.</summary>
    private readonly LatestRead reads = new();

    /// <summary>
    /// This screen's lines an answer showed written, with the newest request number sent when that answer came: a snapshot
    /// read by a request sent before then may not hold them yet.
    /// </summary>
    private readonly Dictionary<Guid, (CountSheetLine Line, int Turn)> confirmed = [];

    /// <summary>Numbers a request that answers with the count (an add, a change, a delete, a read); pass it to <see cref="Load(CountDetail, int)"/>.</summary>
    public int Begin() => reads.Start();

    /// <summary>Whether no request was numbered after <paramref name="turn"/>.</summary>
    public bool IsLatest(int turn) => reads.IsLatest(turn);

    /// <summary>Empties the sheet for another count; answers still on their way for this one are dropped.</summary>
    public void Clear()
    {
        reads.Start();
        pending.Clear();
        stored = [];
        confirmed.Clear();
    }

    /// <summary>
    /// The server's lines from the answer to request <paramref name="turn"/> (review 12, platform I1). Answers may arrive out
    /// of order: any answer takes this screen's pending lines it holds off the pending list (they are written); only the
    /// newest request's answer replaces the list, keeping this screen's lines confirmed after that request was sent; an
    /// older answer only adds the pending lines it confirms. True when this was the newest request's answer.
    /// </summary>
    public bool Load(CountDetail detail, int turn)
    {
        var lines = detail.Lines.Select(ToLine).ToList();
        var held = lines.ToDictionary(l => l.LineId);
        foreach (var mine in pending.Where(l => held.ContainsKey(l.LineId)).ToList())
        {
            confirmed[mine.LineId] = (held[mine.LineId], reads.Current);
            pending.Remove(mine);
            if (!reads.IsLatest(turn) && stored.All(l => l.LineId != mine.LineId))
            {
                stored.Insert(0, held[mine.LineId]);
            }
        }

        if (!reads.IsLatest(turn))
        {
            return false;
        }

        // A line this screen saw written after the request was sent may be missing from its snapshot: keep it. A line
        // confirmed before the request was sent and missing from it is gone (deleted meanwhile).
        var later = confirmed.Values.Where(c => c.Turn >= turn && !held.ContainsKey(c.Line.LineId)).Select(c => c.Line).ToList();
        foreach (var settled in confirmed.Where(c => c.Value.Turn < turn).Select(c => c.Key).ToList())
        {
            confirmed.Remove(settled);
        }

        stored = [.. later, .. lines];
        return true;
    }

    /// <summary>The server's lines, as the answer to a request sent now (one read nothing else overtakes).</summary>
    public void Load(CountDetail detail) => Load(detail, Begin());

    /// <summary>A stored line as the sheet shows it.</summary>
    private CountSheetLine ToLine(CountLineInfo l)
    {
        // The line as it was entered when its unit is known here (the base unit, or one of a card chosen on this screen).
        var name = l.EnteredUnitId is not { } unit || unit == l.BaseUnitId ? l.BaseUnitName : KnownUnits.GetValueOrDefault(unit);
        return new CountSheetLine(
            l.LineId, l.ProductId, l.InternalCode, l.Designation, l.ConditionId, l.ConditionName,
            name is null ? l.Quantity : l.EnteredQuantity ?? l.Quantity, name ?? l.BaseUnitName, l.Quantity, l.BaseUnitName, false, Stored: l);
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

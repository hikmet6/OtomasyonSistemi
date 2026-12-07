using MudBlazor;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Web.Ui.Search;

/// <summary>
/// The names the stock screens look ids up in: the locations the user may see, the storage conditions and the units.
/// A list the user may not read stays empty and the screens fall back to plain text.
/// </summary>
public sealed record StockLookups(
    IReadOnlyDictionary<Guid, BinBranchSummary> Branches,
    IReadOnlyDictionary<Guid, StorageConditionInfo> Conditions,
    IReadOnlyDictionary<Guid, UnitSummary> Units)
{
    public static readonly StockLookups Empty = new(
        new Dictionary<Guid, BinBranchSummary>(), new Dictionary<Guid, StorageConditionInfo>(), new Dictionary<Guid, UnitSummary>());

    public string BranchCode(Guid id) => Branches.TryGetValue(id, out var branch) ? branch.Code : "Lokasyon";

    public string BranchName(Guid id) => Branches.TryGetValue(id, out var branch) ? $"{branch.Name} ({branch.Code})" : "Lokasyon";

    public string ConditionName(Guid id) => Conditions.TryGetValue(id, out var condition) ? condition.Name : "Belirtilmemiş";

    public Color ConditionColor(Guid id) => Conditions.TryGetValue(id, out var condition)
        ? SearchNames.ConditionColor(condition.Priority, condition.IsUnspecified)
        : SearchNames.ConditionColor(int.MaxValue, unspecified: true);

    /// <summary>The color of a condition share of a search card, which carries the priority itself.</summary>
    public Color ConditionColor(SearchConditionQuantity share) =>
        SearchNames.ConditionColor(share.Priority, Conditions.TryGetValue(share.ConditionId, out var condition) && condition.IsUnspecified);

    public string UnitSymbol(Guid id) => Units.TryGetValue(id, out var unit) ? unit.Symbol : string.Empty;

    public string UnitName(Guid id) => Units.TryGetValue(id, out var unit) ? unit.Name : "?";
}

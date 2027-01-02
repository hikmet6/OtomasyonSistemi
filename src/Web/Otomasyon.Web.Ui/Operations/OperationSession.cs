using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.Web.Ui.Operations;

/// <summary>
/// What every stock operation screen loads once (issue 11): the locations the user may operate at and the one chosen
/// (<see cref="LocationPreference"/> order), the storage conditions, the bins and areas of the chosen location, and the
/// reason lists. One operation is one location; the screens never mix two.
/// </summary>
public sealed class OperationSession(IInventoryClient inventory, IStockOperationsClient operations, LocationPreference location)
{
    private readonly Dictionary<StockReasonScope, IReadOnlyList<StockReasonInfo>> reasons = [];
    private readonly Dictionary<StockReasonScope, string?> reasonsNotRead = [];

    // How many times a location was chosen on the screen: a read under way since before that does not put its own in its place.
    private int choices;

    /// <summary>Every location whose bins the user may see; the ones they may operate at are <see cref="Branches"/>.</summary>
    public IReadOnlyList<BinBranchSummary> Visible { get; private set; } = [];

    public IReadOnlyList<BinBranchSummary> Branches { get; private set; } = [];

    public BinBranchSummary? Branch { get; private set; }

    public IReadOnlyList<StorageConditionInfo> Conditions { get; private set; } = [];

    /// <summary>Why <see cref="Conditions"/> is empty, when it could not be read.</summary>
    public string? ConditionsNotRead { get; private set; }

    public StockLookups Lookups { get; private set; } = StockLookups.Empty;

    /// <summary>The bins and areas of the chosen location.</summary>
    public IReadOnlyDictionary<Guid, BinInfo> Bins { get; private set; } = new Dictionary<Guid, BinInfo>();

    public bool Loading { get; private set; } = true;

    /// <summary>Why <see cref="Visible"/> is empty, when the locations could not be read: the user may well have one.</summary>
    public string? LocationsNotRead { get; private set; }

    /// <summary>The bins of the chosen location are on their way: what it has, and what lies there, is not known yet.</summary>
    public bool ReadingBins { get; private set; }

    /// <summary>What the server said when <see cref="Bins"/> of the chosen location could not be read.</summary>
    public string? BinsError { get; private set; }

    /// <summary>The conditions a form offers: the active ones, by priority.</summary>
    public IEnumerable<StorageConditionInfo> ActiveConditions => Conditions.Where(c => c.IsActive).OrderBy(c => c.Priority);

    /// <summary>The condition an entry starts with (Kutulu, the default of 10-S2).</summary>
    public Guid? DefaultConditionId => (Conditions.FirstOrDefault(c => c.IsDefault) ?? Conditions.FirstOrDefault(c => !c.IsUnspecified))?.Id;

    public BinInfo? Area(BinKind kind) => Bins.Values.FirstOrDefault(b => b.Kind == kind);

    /// <summary>Whether the chosen location keeps reservations (its Ayrılanlar area is enabled); not known without its bins, the server decides then.</summary>
    public bool ReservedAreaOpen => BinsError is not null || Area(BinKind.Reserved) is { Enabled: true };

    /// <summary>The shelf a form was given before its location was known, if it may stay there; null for one of another location.</summary>
    public BinInfo? Here(BinInfo? bin) => Branch is null || bin?.BranchId == Branch.BranchId ? bin : null;

    public string? BinCode(Guid id) => Bins.TryGetValue(id, out var bin) ? OperationTexts.BinName(bin) : null;

    public string BranchName(Guid id) => Visible.FirstOrDefault(b => b.BranchId == id) is { } branch ? $"{branch.Name} ({branch.Code})" : "Başka lokasyon";

    public async Task LoadAsync()
    {
        var before = choices;
        var branchCall = inventory.GetBinBranchesAsync();
        // Read again for the locations' sake, the conditions already there stay.
        var conditionCall = Conditions.Count == 0 ? inventory.GetStorageConditionsAsync() : null;
        await Task.WhenAll(branchCall, conditionCall ?? Task.CompletedTask);
        var branchList = branchCall.Result;
        Visible = branchList.Succeeded ? branchList.Value! : [];
        Branches = [.. Visible.Where(b => b.CanOperate)];
        LocationsNotRead = OperationTexts.LocationsNotRead(branchList);
        if (conditionCall?.Result is { } conditions)
        {
            Conditions = conditions.Succeeded ? conditions.Value! : [];
            ConditionsNotRead = OperationTexts.ConditionsNotRead(conditions);
        }

        Lookups = new StockLookups(
            Visible.ToDictionary(b => b.BranchId, b => new StockBranchSummary(b.BranchId, b.Code, b.Name)),
            Conditions.ToDictionary(c => c.Id),
            new Dictionary<Guid, UnitSummary>());
        var initial = await location.InitialAsync([.. Branches.Select(b => b.BranchId)], allowAll: false) ?? (Branches.Count == 1 ? Branches[0].BranchId : null);
        if (choices == before)
        {
            // Otherwise the form is the chosen location's by now, and may have been sent for it.
            await SetBranchAsync(initial);
        }

        Loading = false;
    }

    /// <summary>A location chosen on a screen: it is <see cref="Branch"/> at once, remembered for the next screen, and its bins are read.</summary>
    public Task ChooseAsync(Guid? branchId)
    {
        choices++;
        location.Remember(branchId);
        return SetBranchAsync(branchId);
    }

    /// <summary>The active reasons of a scope, read once per screen.</summary>
    public async Task<IReadOnlyList<StockReasonInfo>> ReasonsAsync(StockReasonScope scope)
    {
        if (reasons.TryGetValue(scope, out var known))
        {
            return known;
        }

        var result = await operations.GetReasonsAsync(scope);
        reasonsNotRead[scope] = OperationTexts.ReasonsNotRead(result);
        return reasons[scope] = result.Succeeded ? result.Value! : [];
    }

    /// <summary>Why the reasons of a scope are empty, when they were asked for and could not be read.</summary>
    public string? ReasonsNotRead(StockReasonScope scope) => reasonsNotRead.GetValueOrDefault(scope);

    /// <summary>What could not be read, once more: the locations, else the bins of the chosen one.</summary>
    public Task ReadAgainAsync() => LocationsNotRead is not null ? LoadAsync() : SetBranchAsync(Branch?.BranchId);

    private async Task SetBranchAsync(Guid? branchId)
    {
        Branch = Branches.FirstOrDefault(b => b.BranchId == branchId);
        if (Branch is null)
        {
            Bins = new Dictionary<Guid, BinInfo>();
            BinsError = null;
            ReadingBins = false;
            return;
        }

        ReadingBins = true;
        var bins = await inventory.GetBinsAsync(Branch.BranchId);
        if (Branch?.BranchId != branchId)
        {
            return; // Another location was chosen meanwhile: these are not its bins.
        }

        ReadingBins = false;
        Bins = bins.Succeeded ? bins.Value!.ToDictionary(b => b.Id) : new Dictionary<Guid, BinInfo>();
        BinsError = bins.Succeeded ? null : bins.ErrorText;
    }
}

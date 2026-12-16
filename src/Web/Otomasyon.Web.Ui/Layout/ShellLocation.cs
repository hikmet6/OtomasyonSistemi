using System.Security.Claims;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Auth;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Pending;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.Web.Ui.Layout;

/// <summary>
/// The location of the top bar (issue 16b, K6 c): the locations whose stock the user may see and the one chosen, kept in
/// <see cref="LocationPreference"/>'s store. It starts Bekleyen İşler for the signed-in user and follows every choice made
/// (here or on a screen). It is where screens start; screens already open keep their own selector (Denetleyici kararı 5).
/// </summary>
public sealed class ShellLocation
{
    public const string AllLocations = "Tüm lokasyonlar";

    private readonly IStockClient stock;
    private readonly LocationPreference location;
    private readonly PendingWork pending;
    private readonly ISearchClient search;
    private string? startedFor;

    public ShellLocation(IStockClient stock, LocationPreference location, PendingWork pending, ISearchClient search)
    {
        this.stock = stock;
        this.location = location;
        this.pending = pending;
        this.search = search;
        location.Changed += branch =>
        {
            Current = branch;
            Changed?.Invoke();
        };
    }

    /// <summary>Raised when the locations are read or another one is chosen.</summary>
    public event Action? Changed;

    /// <summary>The locations whose stock the user may see; empty without the stock view (the selector is hidden then).</summary>
    public IReadOnlyList<StockBranchSummary> Branches { get; private set; } = [];

    /// <summary>The chosen location; null for all locations.</summary>
    public Guid? Current { get; private set; }

    /// <summary>The user menu's device line ("Cihaz: Tezgâh · Telefon", K2); null when this browser is no approved device.</summary>
    public string? DeviceLine { get; private set; }

    /// <summary>"Depo (DEPO1)" or "Tüm lokasyonlar".</summary>
    public string Title => Branches.FirstOrDefault(b => b.BranchId == Current) is { } branch ? $"{branch.Name} ({branch.Code})" : AllLocations;

    /// <summary>The short name of the phone's top bar: the code, or "Tümü".</summary>
    public string ShortTitle => Branches.FirstOrDefault(b => b.BranchId == Current)?.Code ?? "Tümü";

    /// <summary>
    /// Reads the user's locations and the starting one, and starts Bekleyen İşler, once per signed-in user (a browser tab
    /// keeps its services across sign-outs).
    /// </summary>
    public async Task StartAsync(ClaimsPrincipal user)
    {
        var who = user.Identity?.Name;
        if (who is null || who == startedFor)
        {
            return;
        }

        startedFor = who;
        Branches = [];
        Current = null;
        DeviceLine = null;
        var device = search.GetCurrentDeviceAsync();
        if (user.HasPermission(InventoryPermissions.StockView))
        {
            var list = await stock.GetStockBranchesAsync();
            Branches = list.Succeeded ? [.. list.Value!] : [];
            Current = await location.InitialAsync([.. Branches.Select(b => b.BranchId)]);
        }

        DeviceLine = ShellTexts.DeviceLine((await device).Value);
        Changed?.Invoke();
        await pending.UseAsync(user.HasPermission, Current);
    }

    /// <summary>Forgets the user (signed out), so the next one starts afresh.</summary>
    public void Stop() => startedFor = null;

    /// <summary>A choice in the top bar: remembered for the screens, and followed by Bekleyen İşler.</summary>
    public Task ChooseAsync(Guid? branchId) => location.RememberAsync(branchId);
}

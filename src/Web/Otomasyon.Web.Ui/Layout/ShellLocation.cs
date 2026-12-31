using System.Security.Claims;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Auth;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Notifications;
using Otomasyon.Web.Ui.Pending;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.Web.Ui.Layout;

/// <summary>
/// The location of the top bar (issue 16b, K6 c): the locations whose stock the user may see and the one chosen, kept in
/// <see cref="LocationPreference"/>'s store. It starts Bekleyen İşler and the notifications for the signed-in user and moves its counts with
/// every choice of one of those locations (here or on a screen); a screen's choice outside them (a user without the stock
/// view) leaves the counts and the caption on what the top bar shows. It is where screens start; screens already open keep
/// their own selector (Denetleyici kararı 5).
/// </summary>
public sealed class ShellLocation
{
    public const string AllLocations = "Tüm lokasyonlar";

    private readonly IStockClient stock;
    private readonly LocationPreference location;
    private readonly PendingWork pending;
    private readonly ISearchClient search;
    private readonly PendingLive pendingLive;
    private readonly NotificationFeed notifications;
    private string? startedFor;
    private bool branchesRead;
    private Task? starting;

    // Moves on whenever the user is forgotten: a start or retry of an earlier turn changes nothing (fix round M-4).
    private int generation;

    public ShellLocation(
        IStockClient stock, LocationPreference location, PendingWork pending, ISearchClient search, PendingLive pendingLive, NotificationFeed notifications)
    {
        this.notifications = notifications;
        this.pendingLive = pendingLive;
        this.stock = stock;
        this.location = location;
        this.pending = pending;
        this.search = search;
        location.Changed += Follow;
    }

    /// <summary>Raised when the locations are read, another one is chosen, or the user signs out.</summary>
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
    /// keeps its services across sign-outs). Another user starts afresh: the previous one's counts, locations and device
    /// line are gone before anything is read. A failed read of the locations is tried again on the next call. Calls while a
    /// start or a retry is on its way share it, so the layout's renders ask each endpoint once (review 16b B-3); a start
    /// whose user signed out meanwhile stops at its next step and changes nothing (fix round M-4).
    /// </summary>
    public Task StartAsync(ClaimsPrincipal user)
    {
        var who = user.Identity?.Name;
        if (who is null)
        {
            return Task.CompletedTask;
        }

        if (who == startedFor)
        {
            if (starting is { IsCompleted: false })
            {
                return starting;
            }

            return branchesRead || !user.HasPermission(InventoryPermissions.StockView)
                ? Task.CompletedTask
                : starting = RetryAsync(generation);
        }

        Forget();
        startedFor = who;
        return starting = BeginAsync(user, generation);
    }

    /// <summary>Forgets the user (signed out): the next one starts afresh, and nothing of this one stays on screen.</summary>
    public void Stop()
    {
        if (startedFor is null && Branches.Count == 0 && DeviceLine is null && !pending.Loaded)
        {
            return;
        }

        Forget();
        Changed?.Invoke();
    }

    /// <summary>A choice in the top bar: remembered for the screens, and followed by Bekleyen İşler.</summary>
    public Task ChooseAsync(Guid? branchId) => location.RememberAsync(branchId);

    private async Task BeginAsync(ClaimsPrincipal user, int turn)
    {
        var device = search.GetCurrentDeviceAsync();
        if (user.HasPermission(InventoryPermissions.StockView))
        {
            await ReadBranchesAsync(turn, device);
        }
        else
        {
            branchesRead = true;
        }

        var line = ShellTexts.DeviceLine((await device).Value);
        if (turn != generation)
        {
            return;
        }

        DeviceLine = line;
        Changed?.Invoke();
        // The notifications are of every location the person may see, whatever the top bar shows (T2-13).
        await Task.WhenAll(pending.UseAsync(user.HasPermission, Current), notifications.UseAsync());
        if (turn == generation)
        {
            // From now on live signals read Bekleyen İşler and the notifications again (issue 17, K11).
            pendingLive.Attach();
        }
    }

    private async Task RetryAsync(int turn)
    {
        if (await ReadBranchesAsync(turn, null) && turn == generation)
        {
            Changed?.Invoke();
            await pending.SetBranchAsync(Current);
        }
    }

    private void Forget()
    {
        generation++;
        startedFor = null;
        starting = null;
        branchesRead = false;
        Branches = [];
        Current = null;
        DeviceLine = null;
        pendingLive.Detach();
        pending.Reset();
        notifications.Reset();
    }

    private async Task<bool> ReadBranchesAsync(int turn, Task<ApiResult<CurrentDeviceResponse>>? device)
    {
        var list = await stock.GetStockBranchesAsync();
        if (turn != generation || !list.Succeeded)
        {
            return false;
        }

        IReadOnlyList<StockBranchSummary> branches = [.. list.Value!];
        var current = await location.InitialAsync([.. branches.Select(b => b.BranchId)], device: device);
        if (turn != generation)
        {
            return false;
        }

        Branches = branches;
        Current = current;
        branchesRead = true;
        return true;
    }

    private void Follow(Guid? branchId)
    {
        if (startedFor is null || branchId is { } chosen && Branches.All(b => b.BranchId != chosen) || branchId == Current)
        {
            return;
        }

        Current = branchId;
        Changed?.Invoke();
        _ = pending.SetBranchAsync(branchId);
    }
}

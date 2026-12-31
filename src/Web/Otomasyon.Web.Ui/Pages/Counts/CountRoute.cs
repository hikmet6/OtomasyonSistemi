using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Operations;

namespace Otomasyon.Web.Ui.Pages.Counts;

/// <summary>
/// Where the user goes on from a count: "Sonraki raf" and "Sonraki onay" of its page (T2-10, K8 and K12). It only reads; the page asks,
/// begins and navigates. What the page knows is passed in as it stood at the press. A result names the full count only when one goes on:
/// without one the way back is the page's own, which may have changed while this was looked for.
/// </summary>
public sealed class CountRoute(ICountsClient counts, ICountRoundsClient rounds)
{
    /// <summary>
    /// The count that waits for approval next after <paramref name="countId"/>, in the full count's order while one goes on, else the one
    /// begun next after it; without a count and a failure, none waits.
    /// </summary>
    /// <param name="known">The full count the page knows to go on at the location.</param>
    public async Task<(Guid? Next, Guid? Round, string? Failure)> FindWaitingAsync(CountListItem header, Guid countId, CountRoundItem? known)
    {
        var (open, failure) = await OpenRoundAsync(header.BranchId, known);
        if (failure is not null)
        {
            return (null, null, failure);
        }

        if (open is not null)
        {
            return (CountRoundScreen.NextWaiting(open.Places, header.BinId, countId)?.CountId, open.Header.Id, null);
        }

        var waiting = await counts.ListAsync(new CountListQuery(CountState.Pending, header.BranchId, Take: 200));
        return waiting.Value is { } list ? (CountFlow.NextWaiting(list.Items, header)?.Id, null, null) : (null, null, waiting.ErrorText);
    }

    /// <summary>The place "Sonraki raf" goes to, and the full count it is of; without a place, why not.</summary>
    /// <param name="known">The full count the page knows to go on at the location.</param>
    /// <param name="declined">The shelf offered last and not begun: the way goes on after it.</param>
    public async Task<((Guid BinId, string Code, BinKind Kind)? Place, Guid? Round, string None, bool Failed)> FindNextAsync(
        CountListItem header, CountRoundItem? known, (Guid BinId, string Code)? declined)
    {
        var (open, failure) = await OpenRoundAsync(header.BranchId, known);
        if (failure is not null)
        {
            return (null, null, failure, true);
        }

        if (open is not null)
        {
            return CountRoundScreen.NextPlace(open.Places, declined?.BinId ?? header.BinId) is { } place
                ? ((place.BinId, place.BinCode, place.Kind), open.Header.Id, string.Empty, false)
                : (null, null, CountRoundScreen.NoneLeft, false);
        }

        var shelves = await counts.GetUncountedAsync(new UncountedQuery(header.BranchId));
        if (shelves.Value is not { } list)
        {
            return (null, null, shelves.ErrorText, true);
        }

        var next = CountFlow.NextShelf(list.Items, declined?.Code ?? (header.BinKind == BinKind.Shelf ? header.BinCode : null))
            // Nothing but the shelf the user would not begin.
            ?? list.Items.FirstOrDefault(s => s.BinId == declined?.BinId && s.OpenCountCode is null);
        return next is { } shelf ? ((shelf.BinId, shelf.Code, BinKind.Shelf), null, string.Empty, false)
            : (null, null, "Sayılmamış stoklu raf kalmadı.", false);
    }

    /// <summary>The full count that goes on at the location, with its places as they stand now; null without one.</summary>
    private async Task<(CountRoundDetail? Round, string? Failure)> OpenRoundAsync(Guid branchId, CountRoundItem? known)
    {
        if (known is not null)
        {
            var same = await rounds.GetAsync(known.Id);
            if (same.Value is not { Header.IsOpen: false })
            {
                return (same.Value, same.Succeeded ? null : same.ErrorText);
            }
        }

        // The open one comes first in the list.
        var list = await rounds.ListAsync(new CountRoundQuery(branchId, Take: 1));
        if (list.Value?.Items.FirstOrDefault() is not { IsOpen: true } open)
        {
            return (null, list.Succeeded ? null : list.ErrorText);
        }

        var round = await rounds.GetAsync(open.Id);
        return (round.Value, round.Succeeded ? null : round.ErrorText);
    }
}

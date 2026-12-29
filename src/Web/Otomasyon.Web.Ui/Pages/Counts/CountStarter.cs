using MudBlazor;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Operations;

namespace Otomasyon.Web.Ui.Pages.Counts;

/// <summary>
/// "Sayıma başla" as every count screen offers it (the start box, an uncounted shelf, "Sonraki raf"): the question that
/// names the shelf and its last count, and nothing on it (the count is blind), then the start under one key per shelf. An area
/// (Gelenler, Hasarlı; T2-10) has a question of its own: which work stops until it is counted.
/// </summary>
public sealed class CountStarter(ICountsClient counts, IDialogService dialogs)
{
    private readonly IdempotencyKeyHolder keys = new();

    /// <summary>Whether a count also stops goods going onto the shelf (the server's setting, from the summary).</summary>
    public bool LocksEntry { get; set; } = true;

    /// <summary>The count started, or why not; both null when the user said "Vazgeç".</summary>
    public async Task<(CountDetail? Started, string? Error)> AskAndStartAsync(Guid branchId, Guid binId, string binCode, BinKind place = BinKind.Shelf)
    {
        // The shelf's own latest approved count, by its id (a code search for AA1 also finds AA10…; review 12, platform M3).
        var history = await counts.ListAsync(new CountListQuery(CountState.Done, branchId, Take: 1, BinId: binId));
        var last = history.Value?.Items.FirstOrDefault(i => i.BinId == binId) is { } done ? done.ReviewedAt ?? done.StartedAt : (DateTimeOffset?)null;
        var answer = await dialogs.ShowMessageBoxAsync(
            $"Sayıma başla: {BinNames.Place(binCode)}", CountTexts.StartQuestion(binCode, last, LocksEntry, place), yesText: "Sayıma başla", cancelText: "Vazgeç");
        if (answer != true)
        {
            return (null, null);
        }

        var request = new StartCountRequest(null, binId);
        var result = await counts.StartAsync(request with { IdempotencyKey = keys.KeyFor(request) });
        if (!result.Succeeded)
        {
            return (null, result.ErrorText);
        }

        keys.Succeeded();
        return (result.Value, null);
    }
}

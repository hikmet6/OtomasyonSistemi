using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Live;

namespace Otomasyon.Web.Ui.Search;

/// <summary>
/// What Raf Sorgula shows: one bin and the pages of its contents. Each load cancels the one before it, and an answer
/// that comes back after a newer load (or a page asked for another bin) is dropped, so a slow first scan never puts its
/// rows under the header of the second (review 08 platform I1).
/// </summary>
public sealed class BinQuery(
    Func<string, CancellationToken, Task<ApiResult<BinInfo>>> resolve,
    Func<Guid, int, int, CancellationToken, Task<ApiResult<BinContents>>> contents,
    int pageSize) : IDisposable
{
    public const string TimedOut = "Sunucu yanıt vermedi; yeniden deneyin.";

    private readonly LiveListReload reload = new(pageSize);
    private CancellationTokenSource? running;
    private int generation;

    public BinInfo? Bin { get; private set; }

    public List<BinContentRow> Rows { get; private set; } = [];

    public int Total { get; private set; }

    public bool Busy { get; private set; }

    public string? Error { get; private set; }

    public bool HasMore => Bin is not null && Rows.Count < Total;

    /// <summary>The shelf changed while more than a page was shown: the screen offers Yenile (issue 17, K12).</summary>
    public bool Stale { get; private set; }

    /// <summary>
    /// Whether a stock signal changes what is shown: the shelf itself, or a product on it at its location, whose allocation
    /// may have changed without a movement (T2-03).
    /// </summary>
    public bool Concerns(LiveSignal signal) => Bin is { } shown && (signal.TouchesBin(shown.Id)
        || (LiveMatch.Concerns(signal, shown.BranchId) && LiveMatch.TouchesAny(signal, Rows.Select(r => r.ProductId))));

    /// <summary>
    /// The page is gone (review 08 fix round R7): the call in flight is cancelled and its answer dropped like that of a
    /// superseded load; nothing more is asked.
    /// </summary>
    public void Dispose() => GiveUp();

    /// <summary>Shows no bin, as before the first load; an answer still on its way is dropped.</summary>
    public void Clear()
    {
        GiveUp();
        reload.Loading();
        (Bin, Rows, Total, Busy, Error, Stale) = (null, [], 0, false, null, false);
    }

    private void GiveUp()
    {
        generation++;
        if (running is { } source)
        {
            running = null;
            source.Cancel();
            source.Dispose();
        }
    }

    /// <summary>
    /// Opens the bin of a label: its first page. Returns false when a newer load took its place. A signal that came meanwhile
    /// does not hold the rows back: the screen asks <see cref="TakeReload"/> afterwards (review 17 fix round N-2).
    /// </summary>
    public Task<bool> LoadAsync(string label)
    {
        reload.Loading();
        Stale = false;
        return OpenAsync(label);
    }

    /// <summary>
    /// After a load or "Daha fazla": true, once, when a signal waited for it; the screen then starts <see cref="ReloadAsync"/>
    /// without making the user wait for it.
    /// </summary>
    public bool TakeReload() => reload.Again(Busy);

    private async Task<bool> OpenAsync(string label)
    {
        if (running is { } previous)
        {
            await previous.CancelAsync();
            previous.Dispose();
        }

        var source = running = new CancellationTokenSource();
        var mine = ++generation;
        Busy = true;
        Error = null;
        try
        {
            var found = await resolve(label, source.Token);
            if (mine != generation)
            {
                return false;
            }

            if (!found.Succeeded)
            {
                (Bin, Rows, Total, Busy, Error) = (null, [], 0, false, found.ErrorText);
                return true;
            }

            Bin = found.Value!;
            Rows = [];
            Total = 0;
            var page = await contents(Bin.Id, 0, pageSize, source.Token);
            if (mine != generation)
            {
                return false;
            }

            Busy = false;
            Rows = page.Succeeded ? [.. page.Value!.Rows] : [];
            Total = page.Value?.Total ?? 0;
            Error = page.Succeeded ? null : page.ErrorText;
            return true;
        }
        catch (OperationCanceledException)
        {
            if (mine != generation)
            {
                return false;
            }

            (Busy, Error) = (false, TimedOut);
            return true;
        }
    }

    /// <summary>
    /// The live read (issue 17, K12): the shown bin's first page again, replacing the rows when it is in, without the busy
    /// mark; a failed read keeps them. A load or "Daha fazla" in flight is never dropped: the read waits for it, and one
    /// overtaken by it does not fold the rows back (review 17 platform I-1). With more than a page shown, <see cref="Stale"/>
    /// is set: the screen offers Yenile instead.
    /// </summary>
    public async Task ReloadAsync()
    {
        if (Bin is not { } bin || running is not { } source)
        {
            return;
        }

        switch (reload.Next(Busy, Rows.Count))
        {
            case LiveReloadStep.Later:
                return;
            case LiveReloadStep.ShowBar:
                Stale = true;
                return;
        }

        var (mine, shown) = (generation, Rows.Count);
        try
        {
            var page = await contents(bin.Id, 0, pageSize, source.Token);
            if (page.Succeeded && reload.Applies(mine == generation && Bin?.Id == bin.Id, Busy, shown, Rows.Count))
            {
                Rows = [.. page.Value!.Rows];
                Total = page.Value.Total;
                Error = null;
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded or gone; the next signal reads again.
        }

        if (TakeReload())
        {
            await ReloadAsync();
        }
    }

    /// <summary>The next page of the bin shown; dropped when another bin was opened meanwhile.</summary>
    public async Task MoreAsync()
    {
        if (Bin is not { } bin || running is not { } source)
        {
            return;
        }

        var mine = generation;
        Busy = true;
        try
        {
            var page = await contents(bin.Id, Rows.Count, pageSize, source.Token);
            if (mine != generation || Bin?.Id != bin.Id)
            {
                return;
            }

            Busy = false;
            if (!page.Succeeded)
            {
                Error = page.ErrorText;
                return;
            }

            Error = null;
            Rows.AddRange(page.Value!.Rows);
            Total = page.Value.Total;
        }
        catch (OperationCanceledException) when (mine == generation)
        {
            (Busy, Error) = (false, TimedOut);
        }
        catch (OperationCanceledException)
        {
        }
    }
}

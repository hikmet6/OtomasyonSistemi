using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;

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

    private CancellationTokenSource? running;
    private int generation;

    public BinInfo? Bin { get; private set; }

    public List<BinContentRow> Rows { get; private set; } = [];

    public int Total { get; private set; }

    public bool Busy { get; private set; }

    public string? Error { get; private set; }

    public bool HasMore => Bin is not null && Rows.Count < Total;

    /// <summary>
    /// The page is gone (review 08 fix round R7): the call in flight is cancelled and its answer dropped like that of a
    /// superseded load; nothing more is asked.
    /// </summary>
    public void Dispose()
    {
        generation++;
        if (running is { } source)
        {
            running = null;
            source.Cancel();
            source.Dispose();
        }
    }

    /// <summary>Opens the bin of a label: its first page. Returns false when a newer load took its place.</summary>
    public async Task<bool> LoadAsync(string label)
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
    /// mark; a failed read keeps them. False when more than a page is shown: the screen offers Yenile instead.
    /// </summary>
    public async Task<bool> ReloadAsync()
    {
        if (Bin is not { } bin || running is not { } source)
        {
            return true;
        }

        if (Rows.Count > pageSize)
        {
            return false;
        }

        var mine = generation;
        try
        {
            var page = await contents(bin.Id, 0, pageSize, source.Token);
            if (mine == generation && Bin?.Id == bin.Id && page.Succeeded)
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

        return true;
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

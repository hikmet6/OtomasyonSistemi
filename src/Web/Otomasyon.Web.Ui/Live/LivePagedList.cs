using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Live;

/// <summary>
/// A list read by pages that follows the live signals (ADR 0014, issue 17, K12): the first page under the filters in use,
/// "Daha fazla göster", and the quiet read of a signal, by the rules of <see cref="LiveListReload"/>. An answer overtaken by
/// a newer <see cref="LoadAsync"/> is dropped. The page keeps its filters and texts and says how a page of rows is asked for.
/// Not thread-safe: every call comes from the page's renderer. It is not disposed: the page ends its signals, and an answer
/// that comes after the page was left only changes a list nobody shows.
/// </summary>
/// <param name="pageSize">The rows of one read; a list longer than this gets the "Liste değişti · Yenile" bar.</param>
/// <param name="read">Asks for the page that begins after so many rows, under the filters as they are now.</param>
/// <param name="rows">The rows of an answer and how many there are in all.</param>
/// <param name="keyOf">What names a row: one that comes again with a later page is shown once.</param>
/// <param name="stateHasChanged">Draws the page: only after what no event of its own brought, which is the quiet read.</param>
/// <param name="taken">Hears of every answer that went into the list, once it is in; null after a failed load.</param>
public sealed class LivePagedList<T, TPage>(
    int pageSize,
    Func<int, Task<ApiResult<TPage>>> read,
    Func<TPage, (IReadOnlyList<T> Items, int Total)> rows,
    Func<T, object> keyOf,
    Action stateHasChanged,
    Action<TPage?>? taken = null)
    where TPage : class
{
    private readonly LiveListReload reload = new(pageSize);
    private List<T> items = [];
    private int generation;

    // The rows the server gave, a repeated one too: the next page begins after them.
    private int passed;

    public IReadOnlyList<T> Items => items;

    /// <summary>How many rows there are in all, shown or not.</summary>
    public int Total { get; private set; }

    /// <summary>Rows are left to ask for. Not a matter of <see cref="Items"/> alone: a row that came twice counts for the pages, not for the list.</summary>
    public bool HasMore => passed < Total;

    /// <summary>A load or "Daha fazla göster" is in flight; so it is from the start, before the page asked for the first time.</summary>
    public bool Loading { get; private set; } = true;

    /// <summary>Why the last read failed; a page with one error line for all it does says its own here, until the first page is read again.</summary>
    public string? Error { get; set; }

    /// <summary>The list changed below its first page: the bar stands until it is loaded again.</summary>
    public bool Changed { get; private set; }

    /// <summary>The first page; an answer overtaken by a newer filter is dropped, and a failed one empties the list.</summary>
    public async Task LoadAsync()
    {
        var mine = ++generation;
        Loading = true;
        Changed = false;
        reload.Loading();
        var page = await read(0);
        if (mine != generation)
        {
            return;
        }

        Loading = false;
        Error = page.Succeeded ? null : page.ErrorText;
        Show(page.Value);
        ReadAgainIfAsked();
    }

    /// <summary>
    /// The live read: the first page is read again under the same filters and replaces the list when it is in (a failed read
    /// keeps it); once "Daha fazla göster" brought more, the list stays and the bar offers Yenile. A load in flight is never
    /// dropped: the read waits for it.
    /// </summary>
    public async Task ReloadSilentlyAsync()
    {
        switch (reload.Next(Loading, passed))
        {
            case LiveReloadStep.Later:
                return;
            case LiveReloadStep.ShowBar:
                Changed = true;
                stateHasChanged();
                return;
        }

        var (mine, before) = (generation, passed);
        var page = await read(0);
        if (page.Succeeded && reload.Applies(mine == generation, Loading, before, passed))
        {
            Error = null;
            Show(page.Value);
        }

        stateHasChanged();
        ReadAgainIfAsked();
    }

    /// <summary>
    /// "Daha fazla göster": the next page goes under the rows shown; a failed one leaves them and says why, and a good one takes
    /// away what was said. A row that is shown already means that rows came in above since, so the bar offers Yenile.
    /// </summary>
    public async Task MoreAsync()
    {
        var mine = generation;
        Loading = true;
        var page = await read(passed);
        if (mine != generation)
        {
            return;
        }

        Loading = false;
        if (page.Succeeded)
        {
            var (next, total) = rows(page.Value!);
            var known = items.Select(keyOf).ToHashSet();
            List<T> added = [.. next.Where(row => known.Add(keyOf(row)))];
            items.AddRange(added);
            (passed, Total) = (passed + next.Count, total);
            Changed |= added.Count < next.Count;
            Error = null;
            taken?.Invoke(page.Value);
        }
        else
        {
            Error = page.ErrorText;
        }

        ReadAgainIfAsked();
    }

    private void Show(TPage? page)
    {
        var (first, total) = page is null ? ([], 0) : rows(page);
        (items, passed, Total) = ([.. first], first.Count, total);
        taken?.Invoke(page);
    }

    // A signal waited for a load or "Daha fazla": the read it asked for, now that nothing is in flight (review 17 platform I-1).
    private void ReadAgainIfAsked()
    {
        if (reload.Again(Loading))
        {
            _ = ReloadSilentlyAsync();
        }
    }
}

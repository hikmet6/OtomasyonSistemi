namespace Otomasyon.Web.Ui.Live;

/// <summary>What a list screen does with a live signal.</summary>
public enum LiveReloadStep
{
    /// <summary>Read the first page again, quietly.</summary>
    Read,

    /// <summary>More than a page is shown: the "Liste değişti · Yenile" bar.</summary>
    ShowBar,

    /// <summary>A load or "Daha fazla" is in flight: read once it is done.</summary>
    Later,
}

/// <summary>
/// A list screen's live read (issue 17, K12, review 17 platform I-1). The quiet read never drops what the user asked for:
/// it does not take a load's or a "Daha fazla"'s place but waits for it and runs once it is done; its answer replaces
/// the list only if nothing was loaded meanwhile; a list past its first page gets the bar instead. The screen keeps its own
/// load counter and asks here at each step. Not thread-safe: the screen's renderer owns it.
/// </summary>
public sealed class LiveListReload(int pageSize)
{
    private bool pending;

    /// <summary>A full load starts: it reads the list anyway, so a signal before it asks for nothing more.</summary>
    public void Loading() => pending = false;

    /// <summary>A signal came: what to do with it now.</summary>
    public LiveReloadStep Next(bool busy, int shown)
    {
        if (busy)
        {
            pending = true;
            return LiveReloadStep.Later;
        }

        return shown > pageSize ? LiveReloadStep.ShowBar : LiveReloadStep.Read;
    }

    /// <summary>
    /// The quiet read is in: whether it replaces the list. Not when a newer load took over (that load reads for it), nor
    /// when a load or "Daha fazla" ran meanwhile: then it is asked for again (<see cref="Again"/>).
    /// </summary>
    public bool Applies(bool sameLoad, bool busy, int shownBefore, int shownNow)
    {
        if (!sameLoad)
        {
            return false;
        }

        if (busy || shownBefore != shownNow)
        {
            pending = true;
            return false;
        }

        return true;
    }

    /// <summary>Nothing is in flight now: true, once, when a signal waited and the list is to be read again.</summary>
    public bool Again(bool busy)
    {
        if (busy || !pending)
        {
            return false;
        }

        pending = false;
        return true;
    }
}

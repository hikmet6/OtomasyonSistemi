namespace Otomasyon.Desktop.Tabs;

/// <summary>Why a tab shows no living page. The frame has the words for each.</summary>
public enum TabProblem
{
    /// <summary>This computer has no WebView2 runtime.</summary>
    RuntimeMissing,

    /// <summary>Its WebView2 runtime is older than <see cref="WebEnvironment.LowestRuntime"/>.</summary>
    RuntimeTooOld,

    /// <summary>The browser's folder cannot be made or written.</summary>
    FolderNotWritable,

    /// <summary>The browser did not start within <see cref="WebEnvironment.StartLimit"/>. The next try uses another folder. Or it did, and the page did not come.</summary>
    NotStartedInTime,

    /// <summary>It did not start for a reason of its own, which stands in the log.</summary>
    NotStarted,

    /// <summary>The page threw. It says so itself and offers to open itself anew.</summary>
    PageFailed,

    /// <summary>The page does not react to the person. It may come back.</summary>
    NotResponding,

    /// <summary>The page's process has ended, or the browser's behind all tabs; or a page of the browser's own stands in its place.</summary>
    ProcessEnded,
}

/// <summary>The browser behind the tabs cannot be used, and why.</summary>
public sealed class WebStartException(TabProblem problem, Exception? cause = null) : Exception($"The browser behind the tabs cannot be used: {problem}.", cause)
{
    public TabProblem Problem { get; } = problem;
}

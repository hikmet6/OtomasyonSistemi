namespace Otomasyon.Desktop.Shell;

/// <summary>The one thing to do about a message: what the button beside it says, and what it does.</summary>
public sealed record StatusWay(string Words, Action Go);

/// <summary>
/// The last message of the program, at the left of the status bar. One per workspace: a singleton in the services of its tabs
/// (<see cref="Core.DesktopHost.AddTabServices"/>), so that a service of a page can say something too. The <see cref="WorkspaceView"/> shows it with the time; it
/// is there before any page is. Used on the UI thread.
/// </summary>
public sealed class StatusLine
{
    internal event Action<string, bool, StatusWay?>? Said;

    /// <param name="warning">For what the person has to notice: something was refused or did not work.</param>
    public void Say(string text, bool warning = false, StatusWay? way = null) => Said?.Invoke(text, warning, way);
}

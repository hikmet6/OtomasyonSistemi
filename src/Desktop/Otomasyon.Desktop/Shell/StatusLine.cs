namespace Otomasyon.Desktop.Shell;

/// <summary>
/// The last message of the program, at the left of the status bar. One per workspace: a singleton in the services of its tabs
/// (<see cref="Core.DesktopHost.AddTabServices"/>), so that a service of a page can say something too. The <see cref="WorkspaceView"/> shows it with the time; it
/// is there before any page is. Used on the UI thread.
/// </summary>
public sealed class StatusLine
{
    internal event Action<string, bool>? Said;

    /// <param name="warning">For what the person has to notice: something was refused or did not work.</param>
    public void Say(string text, bool warning = false) => Said?.Invoke(text, warning);
}

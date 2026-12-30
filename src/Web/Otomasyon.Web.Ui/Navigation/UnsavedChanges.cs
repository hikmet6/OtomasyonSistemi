namespace Otomasyon.Web.Ui.Navigation;

/// <summary>
/// The question of the page that has changes nobody saved yet (<see cref="UnsavedLock"/>), for a step that is no navigation:
/// signing out is over before the sign-in page is asked for.
/// </summary>
public sealed class UnsavedChanges
{
    /// <summary>The open page's question; it answers yes at once when everything is saved. Null without such a page.</summary>
    public Func<Task<bool>>? Question { get; set; }

    /// <summary>False: the user stays where the changes are.</summary>
    public Task<bool> MayLeaveAsync() => Question?.Invoke() ?? Task.FromResult(true);
}

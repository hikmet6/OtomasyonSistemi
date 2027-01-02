using System.Collections.ObjectModel;
using Otomasyon.Desktop.Core.Sessions;
using Otomasyon.Desktop.Core.Settings;
using Otomasyon.Web.Http;

namespace Otomasyon.Desktop.Core.People;

/// <summary>
/// Who has something open on this computer, and who is at work now (ADR 0036). At most one workspace is open, the one in front; the others are locked,
/// and the way back into one is the password of its person.
/// </summary>
public sealed class Workspaces : Observable
{
    public const int Most = 3;

    /// <summary>How long the end of the program waits for the server.</summary>
    public static readonly TimeSpan LeaveLimit = TimeSpan.FromSeconds(3);

    private readonly DesktopHost host;
    private readonly DesktopSettings settings;
    private readonly DesktopSignIn signIn;
    private readonly Func<DesktopSession, ILiveConnection> connect;
    private readonly ObservableCollection<Workspace> all = [];

    // Sessions that are being signed out while the person goes on already; the end of the program waits for them too.
    private readonly List<Task> closing = [];

    // The sign-in that waits for its answer, or the last one that did.
    private Task signingIn = Task.CompletedTask;

    // Moves on when everything is closed: a sign-in that waited for its answer then belongs to what was closed.
    private int turn;

    internal Workspaces(DesktopHost host, DesktopSettings settings, DesktopSignIn signIn, Func<DesktopSession, ILiveConnection> connect)
    {
        this.host = host;
        this.settings = settings;
        this.signIn = signIn;
        this.connect = connect;
        All = new(all);
    }

    public ReadOnlyObservableCollection<Workspace> All { get; }

    /// <summary>
    /// The one on the screen. Locked as well, when its session ended while the person was at work: the next sign-in is most likely theirs. Null when
    /// nobody is at work.
    /// </summary>
    public Workspace? Front { get; private set => Set(ref field, value); }

    /// <summary>The locked ones that have more open than "Ana Sayfa": what in them was not saved is lost when the program ends, and nobody can be asked.</summary>
    public IReadOnlyList<Workspace> LockedWithTabs => [.. all.Where(workspace => workspace.Locked is not null && workspace.Tabs.All.Count > 1)];

    /// <summary>
    /// Signs in at the server and brings the person's workspace to the front: the one they have here with all its tabs, or a new one. Whoever was in
    /// front is locked.
    /// </summary>
    public Task<SignInResult> SignInAsync(string userName, string password)
    {
        host.Ui.Verify();
        if (!signingIn.IsCompleted)
        {
            return Task.FromResult(SignInResult.Busy());
        }

        // The server takes a name with a blank behind it for the same one, so it has to be the same here too.
        userName = userName.Trim();
        // Before the server is asked: it would open a session there that finds no place here.
        if (all.Count == Most && !all.Any(workspace => DesktopSettings.SameName.Equals(workspace.User.UserName, userName)))
        {
            return Task.FromResult(SignInResult.NoRoom(computerNotKept: false));
        }

        var asking = AskAsync(userName, password);
        signingIn = asking;
        return asking;
    }

    /// <summary>"Kullanıcı değiştir": locks the workspace in front, and nobody is in front.</summary>
    public void SwitchUser()
    {
        host.Ui.Verify();
        try
        {
            Front?.Lock(LockReason.Switched);
        }
        finally
        {
            Front = null;
        }
    }

    /// <summary>"Çıkış yap" of the person in front: after the questions of their tabs the session is signed out and everything of theirs is closed.</summary>
    /// <returns>False when they stay, or when nobody is at work.</returns>
    public async Task<bool> SignOutAsync()
    {
        host.Ui.Verify();
        if (Front is not { Locked: null } leaving || !await MayLeaveAsync(leaving))
        {
            return false;
        }

        await EndAsync(leaving);
        return true;
    }

    /// <summary>
    /// Closes somebody's locked workspace without them, so that the computer stays usable. What was not saved in it is lost: the window says so before,
    /// with the number of its tabs.
    /// </summary>
    public Task CloseAsync(Workspace workspace)
    {
        host.Ui.Verify();
        return workspace.Locked is null
            ? throw new InvalidOperationException("The workspace of the person at work is closed by signing out, which asks about unsaved changes.")
            : EndAsync(workspace);
    }

    /// <summary>Before the program ends: the questions of whoever is in front. Of the locked ones, <see cref="LockedWithTabs"/> is for a warning.</summary>
    /// <returns>False when the person stays.</returns>
    public async Task<bool> MayLeaveAsync()
    {
        host.Ui.Verify();
        while (Front is { Locked: null } front)
        {
            if (!await MayLeaveAsync(front))
            {
                return false;
            }

            if (front == Front)
            {
                return true;
            }

            // Signed out by the same answer. Whoever is in front by now has not been asked yet.
        }

        return true;
    }

    /// <summary>
    /// Closes everything and asks nobody: the program ends, or works with another server from now on. All sessions are signed out together, and with them
    /// the one a sign-in on its way may bring; after <see cref="LeaveLimit"/> the rest is left to run out. The next sign-in waits for none of that.
    /// </summary>
    public async Task CloseAllAsync()
    {
        host.Ui.Verify();
        turn++;
        if (!signingIn.IsCompleted)
        {
            _ = Track(signingIn);
            signingIn = Task.CompletedTask;
        }

        foreach (var workspace in all.ToArray())
        {
            _ = EndAsync(workspace);
        }

        try
        {
            await Task.WhenAll(closing).WaitAsync(LeaveLimit, host.Clock);
        }
        catch (TimeoutException)
        {
            // Each of them is logged by its session if it comes to nothing.
        }
    }

    /// <summary>
    /// The computer woke up, or its network is there again: the person at work does not wait for the next try of the connection. The locked ones have none.
    /// </summary>
    public void BackAgain()
    {
        host.Ui.Verify();
        _ = Front?.BackAgainAsync();
    }

    /// <summary>Locked while its question was open, the answer came from whoever was there before the lock. One that was closed by then keeps nobody.</summary>
    private static async Task<bool> MayLeaveAsync(Workspace workspace) => await workspace.Tabs.MayLeaveAsync() && workspace.Locked is null;

    /// <returns>False when there is no room for one more person.</returns>
    private bool TryOpen(DesktopSession session)
    {
        // By the id and not by the typed name: a name can have passed to another person.
        var known = all.FirstOrDefault(workspace => workspace.IsOf(session));
        if (known is null && all.Count == Most)
        {
            return false;
        }

        if (known != Front)
        {
            Front?.Lock(LockReason.Switched);
        }

        if (known is not null)
        {
            _ = Track(known.ResumeAsync(session));
            Front = known;
            return true;
        }

        var opened = Create(session);
        try
        {
            all.Add(opened);
            Front = opened;
            return true;
        }
        catch
        {
            // Whoever shows it cannot: it would stay in the list half made, and the person could neither work in it nor sign in to it.
            _ = EndAsync(opened);
            throw;
        }
    }

    private async Task<SignInResult> AskAsync(string userName, string password)
    {
        var begun = turn;
        var result = await signIn.SignInAsync(userName, password);
        if (result.Session is not { } session)
        {
            return result;
        }

        if (begun != turn)
        {
            // Everything was closed meanwhile, and whoever did that waits for this one too.
            await session.CloseAsync();
            return SignInResult.NoAnswer();
        }

        try
        {
            return TryOpen(session) ? result : SignInResult.NoRoom(result.ComputerNotKept);
        }
        finally
        {
            // There was no room, or something threw on the way: what nobody here has would stay on the server until its hours are over.
            if (!all.Any(workspace => workspace.Has(session)))
            {
                _ = Track(session.CloseAsync());
            }
        }
    }

    private Workspace Create(DesktopSession session)
    {
        Workspace? created = null;
        // A screen signs out its own person and nobody else, whoever is in front by then.
        return created = new Workspace(host, settings, connect, session, () => created == Front ? SignOutAsync() : Task.CompletedTask);
    }

    private async Task EndAsync(Workspace workspace)
    {
        if (!all.Contains(workspace))
        {
            return;
        }

        // Before anybody hears of it: a listener that throws is to keep nobody signed in.
        var closed = Track(workspace.CloseAsync());
        try
        {
            all.Remove(workspace);
        }
        finally
        {
            if (Front == workspace)
            {
                Front = null;
            }
        }

        await closed;
    }

    private Task Track(Task task)
    {
        closing.RemoveAll(other => other.IsCompleted);
        closing.Add(task);
        return task;
    }
}

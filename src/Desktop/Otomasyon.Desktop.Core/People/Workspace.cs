using Microsoft.Extensions.Logging;
using Otomasyon.Desktop.Core.Live;
using Otomasyon.Desktop.Core.Sessions;
using Otomasyon.Desktop.Core.Settings;
using Otomasyon.Desktop.Core.Tabs;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Web.Http;
using Otomasyon.Web.Ui.Layout;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Notifications;
using Otomasyon.Web.Ui.Organization;
using Otomasyon.Web.Ui.Pending;

namespace Otomasyon.Desktop.Core.People;

/// <summary>Why a workspace is locked.</summary>
public enum LockReason
{
    /// <summary>Somebody wanted the computer for another person. The session goes on, so what was running in the workspace ends as it should.</summary>
    Switched,

    /// <summary>The server no longer takes the session: it ran out, or an administrator ended it.</summary>
    SessionEnded,
}

/// <summary>
/// What one person has open: the session of their last sign-in, one live connection, the tabs and the services all of them share (ADR 0036). Locked,
/// it stands as it was left, and only that person's password opens it again (<see cref="Workspaces.SignInAsync"/>).
/// </summary>
public sealed class Workspace : Observable
{
    private static readonly TimeSpan Old = TimeSpan.FromMinutes(1);

    private readonly TimeProvider clock;
    private readonly WorkspacePerson person;
    private readonly WorkspaceLive line;
    private readonly WorkspaceServices services;

    // Read by every call of a screen, on whatever thread that is made.
    private volatile DesktopSession session;

    internal Workspace(DesktopHost host, DesktopSettings settings, Func<DesktopSession, ILiveConnection> connect, DesktopSession session, Func<Task> signOut)
    {
        this.session = session;
        clock = host.Clock;
        person = new WorkspacePerson(session.User);
        line = new WorkspaceLive(() => connect(this.session), host.Ui);
        Tabs = new WorkspaceTabs(host.Ui, host.Logs.CreateLogger<WorkspaceTabs>());
        services = new WorkspaceServices(
            host,
            person,
            new WorkspaceAuthClient(signOut),
            new PersonPreferences(settings, session.User.UserName),
            line,
            Tabs,
            () => new HttpClient(new CurrentSessionHandler(() => this.session)) { BaseAddress = session.Server });
        Live = services.Get<LiveUpdates>();
        Pending = services.Get<PendingWork>();
        Notifications = services.Get<NotificationFeed>();
        Shell = services.Get<ShellLocation>();
        Brand = services.Get<CompanyBrand>();
        Logo = services.Get<CompanyLogo>();
        Tabs.Moved += ReadWhatIsOld;
        Open();
    }

    /// <summary>As the last sign-in answered.</summary>
    public CurrentUserResponse User => session.User;

    public WorkspaceTabs Tabs { get; }

    /// <summary>Null while the person is at work in it.</summary>
    public LockReason? Locked { get; private set => Set(ref field, value); }

    /// <summary>For the web views, which make a scope of it for every page they load.</summary>
    public IServiceProvider TabServices => services.Tabs;

    /// <summary>The connection as the whole workspace has it; each tab has <see cref="LiveUpdates"/> of its own, which is silent while the tab is hidden.</summary>
    public LiveUpdates Live { get; }

    public PendingWork Pending { get; }

    public NotificationFeed Notifications { get; }

    public ShellLocation Shell { get; }

    public CompanyBrand Brand { get; }

    public CompanyLogo Logo { get; }

    /// <summary>Whether it works with this very session.</summary>
    internal bool Has(DesktopSession other) => session == other;

    /// <summary>Whether the session is this person's, at the server this workspace works with.</summary>
    internal bool IsOf(DesktopSession other) => (other.Server, other.User.Id) == (session.Server, User.Id);

    /// <summary>The computer slept or had no network: the connection tries at once.</summary>
    internal Task BackAgainAsync() => line.BackAgainAsync();

    /// <summary>Hides what is in it. The pages are not touched, whatever the reason.</summary>
    internal void Lock(LockReason reason)
    {
        if (Locked is not null)
        {
            return;
        }

        try
        {
            Silence();
        }
        finally
        {
            // Whatever a listener makes of the news: it is not to stay open for whoever comes next.
            Locked = reason;
        }
    }

    /// <summary>
    /// Opens it with a new session of the same person: the same tabs, the permissions as they are now, and each tab reads once what it missed. When the
    /// permissions are others, the tabs say of their pages that these still have the old ones.
    /// </summary>
    /// <returns>The end of the session before, which the server may still know.</returns>
    internal Task ResumeAsync(DesktopSession next)
    {
        Lock(LockReason.Switched);
        var last = session;
        session = next;
        Changed(nameof(User));
        person.Become(next.User);
        if (!last.User.Permissions.ToHashSet().SetEquals(next.User.Permissions))
        {
            Tabs.PermissionsChanged();
        }

        // Forgotten first, or it would take the same name for the same start and keep the counts of the old permissions.
        Shell.Stop();
        Open();
        return last.CloseAsync();
    }

    /// <summary>Closes it for good, here in any case and on the server if that answers.</summary>
    internal async Task CloseAsync()
    {
        // First, as a listener that throws may end the rest.
        var signingOut = session.CloseAsync();
        try
        {
            Silence();
            Shell.Stop();
            Tabs.CloseAll();
        }
        finally
        {
            await signingOut;
            await services.DisposeAsync();
        }
    }

    private void Open()
    {
        session.Ended += () => Lock(LockReason.SessionEnded);
        _ = Live.StartAsync(User.UserName);
        _ = Shell.StartAsync(person.Principal);
        Locked = null;
        Tabs.Show(true);
    }

    private void Silence()
    {
        // The tabs first: they are not to hear the connection end, which no person at a screen of theirs would have to be told.
        try
        {
            Tabs.Show(false);
        }
        finally
        {
            Live.Stop();
        }
    }

    /// <summary>
    /// The safety net under the live signals, at the moments the web has it (MainLayout): a page has gone somewhere, or another tab is in front.
    /// </summary>
    private void ReadWhatIsOld()
    {
        if (Locked is not null)
        {
            return;
        }

        var now = clock.GetUtcNow();
        // Changes nothing unless the locations could not be read.
        _ = Shell.StartAsync(person.Principal);
        _ = Pending.RefreshIfOlderAsync(Old, now);
        _ = Notifications.RefreshIfOlderAsync(Old, now);
    }
}

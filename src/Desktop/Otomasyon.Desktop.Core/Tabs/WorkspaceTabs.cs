using System.Collections.ObjectModel;
using Microsoft.Extensions.Logging;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Navigation;

namespace Otomasyon.Desktop.Core.Tabs;

/// <summary>
/// The tabs of a workspace in their order, "Ana Sayfa" first, and the one in front (ADR 0036). Used on the UI thread only, like everything in the
/// core.
/// </summary>
public sealed class WorkspaceTabs : Observable
{
    /// <summary>"Ana Sayfa" among them.</summary>
    public const int Most = 12;

    private readonly ObservableCollection<WorkspaceTab> all;
    private readonly IUiThread ui;
    private readonly ILogger logger;
    private bool shown;

    // The questions of all tabs, as long as they go on.
    private Task<bool> asking = Task.FromResult(false);

    // The tab whose question waits for its answer then, and what ends the waiting when nobody can give one any more.
    private WorkspaceTab? asked;
    private TaskCompletionSource? hidden;

    internal WorkspaceTabs(IUiThread ui, ILogger<WorkspaceTabs> logger)
    {
        this.ui = ui;
        this.logger = logger;
        Home = new WorkspaceTab(this, TabAddress.Home, isPinned: true);
        all = [Home];
        All = new(all);
        Active = Home;
    }

    /// <summary>One tab more than there can be was asked for, by the window or by a page; with the sentence for the person.</summary>
    public event Action<string>? Refused;

    /// <summary>A page has gone to another address, or another tab has come to the front.</summary>
    internal event Action? Moved;

    public ReadOnlyObservableCollection<WorkspaceTab> All { get; }

    public WorkspaceTab Home { get; }

    /// <summary>The one in front. It stays that while the workspace is locked, and is the one in front again afterwards.</summary>
    public WorkspaceTab Active { get; private set => Set(ref field, value); }

    public void Activate(WorkspaceTab tab)
    {
        ui.Verify();
        if (tab == Active || !all.Contains(tab))
        {
            return;
        }

        // In this order: no two tabs are shown at a time.
        Active.Show(false);
        Active = tab;
        tab.Show(shown);
        Moved?.Invoke();
    }

    /// <summary>The screen of an entry of the menu.</summary>
    public WorkspaceTab? ShowScreen(ScreenEntry screen) => ShowScreen(screen.Route);

    /// <summary>
    /// Brings the tab to the front that shows the screen, whatever it is filtered by, or opens one. A tab that has gone on to a page under the screen
    /// does not count: whoever asks for a screen wants the screen.
    /// </summary>
    /// <returns>Null when there is none and no room for one; <see cref="Refused"/> has said so.</returns>
    public WorkspaceTab? ShowScreen(string route)
    {
        if (TabAt(route) is not { } there)
        {
            return OpenNew(route);
        }

        Activate(there);
        return there;
    }

    /// <summary>Another tab, whatever is open already.</summary>
    /// <param name="address">A path of the app with its query; anything else opens nothing.</param>
    /// <param name="behind">The tab in front stays in front.</param>
    public WorkspaceTab? OpenNew(string address, bool behind = false)
    {
        ui.Verify();
        return TabAddress.IsInApp(address) ? Add(new WorkspaceTab(this, address, isPinned: false), behind) : null;
    }

    /// <summary>A tab that shows this file (<see cref="WorkspaceTab.IsDocument"/>). It counts as every other one.</summary>
    /// <param name="behind">The tab in front stays in front.</param>
    /// <returns>Null without room for it, and when the workspace was closed while the file was on its way.</returns>
    public WorkspaceTab? OpenDocument(ExcelFile file, bool behind = false)
    {
        ui.Verify();
        return all.Count == 0 ? null : Add(new WorkspaceTab(this, file), behind);
    }

    /// <summary>The "+": the home view in a tab like any other, where what is chosen opens in its place.</summary>
    public WorkspaceTab? OpenEmpty() => OpenNew(TabAddress.Home);

    /// <summary>Closes the tab, unless its page has changes nobody saved and the person stays with them.</summary>
    /// <returns>Whether it is closed now.</returns>
    public Task<bool> CloseAsync(WorkspaceTab tab) => CloseAsync(tab, next: null);

    /// <summary>"Diğerlerini kapat": closes every other tab but "Ana Sayfa", one after the other and each with its own question. The first "stay" ends it.</summary>
    public async Task CloseOthersAsync(WorkspaceTab tab)
    {
        ui.Verify();
        // First of all, so that the others close behind it and none of them comes to the front for a moment.
        Activate(tab);
        foreach (var other in all.Where(other => other != tab && !other.IsPinned).ToArray())
        {
            if (!await CloseAsync(other, next: tab))
            {
                return;
            }
        }
    }

    /// <param name="tab">The one to close.</param>
    /// <param name="next">The one that comes to the front if the tab is there. Without one, or when that is gone, it is the neighbour on the right, else on the left.</param>
    private async Task<bool> CloseAsync(WorkspaceTab tab, WorkspaceTab? next)
    {
        ui.Verify();
        if (tab.IsPinned || !await tab.MayLeaveAsync())
        {
            return false;
        }

        var place = all.IndexOf(tab);
        if (place >= 0)
        {
            if (tab == Active)
            {
                Activate(next is not null && all.Contains(next) ? next : all[place + 1 < all.Count ? place + 1 : place - 1]);
            }

            Remove(tab);
        }

        return true;
    }

    /// <summary>
    /// The questions of all tabs, one after the other. The first "stay" ends it. While one waits for its answer the person can go on typing in the
    /// others, or open another one: so the tabs are asked again until no question came. Only a tab whose question was answered is not asked again.
    /// Wanted twice, it is one round, and the question that waits comes to the front. Locked meanwhile, it is over: the person stays.
    /// </summary>
    internal Task<bool> MayLeaveAsync()
    {
        if (asking.IsCompleted)
        {
            hidden = new(TaskCreationOptions.RunContinuationsAsynchronously);
            asking = AskAllAsync(hidden.Task);
        }
        else if (asked is not null)
        {
            Activate(asked);
        }

        return asking;
    }

    private async Task<bool> AskAllAsync(Task end)
    {
        HashSet<WorkspaceTab> answered = [];
        int before;
        do
        {
            before = answered.Count;
            foreach (var tab in all.Except(answered).ToArray())
            {
                var answer = tab.MayLeaveAsync();
                if (!answer.IsCompleted)
                {
                    answered.Add(tab);
                    asked = tab;
                    await Task.WhenAny(answer, end);
                    if (end.IsCompleted)
                    {
                        // Another round may go on by now, and what is noted is of that one.
                        return false;
                    }

                    asked = null;
                }

                if (!await answer)
                {
                    return false;
                }
            }
        }
        while (answered.Count > before);

        return true;
    }

    /// <summary>Whether the workspace is the one in front and open, so that its tab in front is seen.</summary>
    internal void Show(bool show)
    {
        shown = show;
        if (!show)
        {
            hidden?.TrySetResult();
            // Who waits for it hears of that later. Whoever asks from now on, the same person after coming back too, begins a round of their own.
            asking = Task.FromResult(false);
            asked = null;
        }

        Active.Show(show);
    }

    /// <summary>The person has others than before. What is open was built for those.</summary>
    internal void PermissionsChanged()
    {
        foreach (var tab in all.ToArray())
        {
            tab.PermissionsChanged();
        }
    }

    /// <summary>The workspace closes, and nobody is asked any more.</summary>
    internal void CloseAll()
    {
        Show(false);
        // One by one: whoever shows them hears of each, and not only that the list was emptied.
        while (all.Count > 0)
        {
            Remove(all[^1]);
        }
    }

    /// <summary>
    /// What is chosen on the pinned home view opens beside it. A link with a query means the screen in that state, so the tab that shows the screen is
    /// sent there.
    /// </summary>
    internal void FollowFromHome(string address)
    {
        if (TabAt(address) is { } there && (!TabAddress.HasQuery(address) || there.Address == address || there.GoTo(address)))
        {
            Activate(there);
        }
        else
        {
            OpenNew(address);
        }
    }

    internal void PageHasGone() => Moved?.Invoke();

    internal void CannotAsk(Exception exception) => logger.LogError(exception, "A page that was to be closed failed to ask about its unsaved changes.");

    private WorkspaceTab? Add(WorkspaceTab tab, bool behind)
    {
        if (all.Count == Most)
        {
            Refused?.Invoke(DesktopTexts.TooManyTabs);
            return null;
        }

        all.Add(tab);
        if (!behind)
        {
            Activate(tab);
        }

        return tab;
    }

    /// <summary>By the path alone, and the one in front before the others.</summary>
    private WorkspaceTab? TabAt(string address)
    {
        var path = TabAddress.PathOf(address);
        return all.OrderByDescending(tab => tab == Active).FirstOrDefault(tab => !tab.IsDocument && TabAddress.PathOf(tab.Address) == path);
    }

    private void Remove(WorkspaceTab tab)
    {
        all.Remove(tab);
        tab.Close();
    }
}

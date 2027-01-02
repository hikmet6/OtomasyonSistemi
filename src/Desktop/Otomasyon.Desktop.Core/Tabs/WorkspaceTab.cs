using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Desktop.Core.Live;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Live;

namespace Otomasyon.Desktop.Core.Tabs;

/// <summary>
/// One tab of a workspace. It outlives its page: the web view may load the page anew after a crash, and then everything known of the page before is
/// dropped, while the tab keeps its address, its title and its place. Only the page that is attached has a say in it.
/// A tab may show a file instead (<see cref="IsDocument"/>). Nothing attaches itself there, so nobody is asked before it closes and no signal reaches it.
/// </summary>
public sealed class WorkspaceTab : Observable, ITabFrame
{
    private readonly WorkspaceTabs tabs;
    private readonly string? documentName;
    private AttachedPage? page;
    private bool closed;

    internal WorkspaceTab(WorkspaceTabs tabs, string address, bool isPinned)
    {
        this.tabs = tabs;
        Address = address;
        IsPinned = isPinned;
    }

    /// <summary>A tab with a file. It has no address, so nothing finds it by one and nothing opens it again.</summary>
    internal WorkspaceTab(WorkspaceTabs tabs, ExcelFile document)
        : this(tabs, "", isPinned: false)
    {
        documentName = document.FileName;
        Document = document;
    }

    /// <summary>"Ana Sayfa", the first tab: it cannot be closed and stays at "/".</summary>
    public bool IsPinned { get; }

    public string Address { get; private set; }

    public bool IsDocument => documentName is not null;

    /// <summary>The file the tab shows. It is nowhere else, and goes when the tab closes.</summary>
    public ExcelFile? Document { get; private set; }

    public string Title => documentName ?? TabLabel.Title(PageTitle, Address);

    /// <summary>An SVG drawing, as the icons of the menu.</summary>
    public string Icon => IsDocument ? TabLabel.DocumentIcon : TabLabel.Icon(Address);

    /// <summary>Whether a person sees it now: the tab in front of the workspace in front, unless that is locked. At most one of the program is.</summary>
    public bool IsShown { get; private set => Set(ref field, value); }

    /// <summary>Its page threw where nothing caught it, or its process ended. The next page that is loaded at <see cref="Address"/> mends it.</summary>
    public bool IsBroken { get; private set => Set(ref field, value); }

    /// <summary>
    /// The person has come back with other permissions than the page was built with, and many screens look at them only then: a button of theirs may be
    /// missing, or be there and the server refuses it. A page that is loaded anew has the right ones. But what was typed goes with the old page, and
    /// not every screen asks about that, so it is for the person to want it.
    /// </summary>
    public bool HasOldPermissions { get; private set => Set(ref field, value); }

    private string? PageTitle { get; set; }

    public void Attach(ITabPage page, IServiceProvider services)
    {
        Drop(mayLeave: false);
        if (closed)
        {
            // Closed while the page was starting.
            return;
        }

        var live = services.GetRequiredService<TabLiveTransport>();
        this.page = new AttachedPage(page, live);
        live.Show(IsShown);
        // By any name: the person of a workspace stays the same as long as the tab lives.
        _ = services.GetRequiredService<LiveUpdates>().StartAsync(nameof(WorkspaceTab));
        IsBroken = false;
    }

    public bool Follow(string address)
    {
        if (page is null || !TabAddress.IsInApp(address))
        {
            return false;
        }

        if (!IsPinned || TabAddress.PathOf(address) == TabAddress.Home)
        {
            return true;
        }

        tabs.FollowFromHome(address);
        return false;
    }

    public void Went(string address)
    {
        if (page is not { } here || !TabAddress.IsInApp(address))
        {
            return;
        }

        if (IsPinned)
        {
            if (!Follow(address))
            {
                // Gone without asking: what was chosen is open now, and the home view comes back.
                here.Page.GoTo(TabAddress.Home);
            }

            return;
        }

        if (TabAddress.PageOf(address) != TabAddress.PageOf(Address))
        {
            // Another page, which was built just now.
            HasOldPermissions = false;
        }

        Address = address;
        Changed(nameof(Address));
        Changed(nameof(Title));
        Changed(nameof(Icon));
        tabs.PageHasGone();
    }

    /// <summary>
    /// The title of the page, as the web view tells it. Until the page is attached that is the address or the title of the page around it, and the tab
    /// keeps the name it has.
    /// </summary>
    public void Titled(string title)
    {
        if (page is not null)
        {
            PageTitle = title;
            Changed(nameof(Title));
        }
    }

    /// <summary>To be told when the page threw where nothing caught it, or when its process ended.</summary>
    public void Broke()
    {
        Drop(mayLeave: true);
        IsBroken = true;
    }

    /// <summary><see cref="IsBroken"/> stays what it is until the new page is there. A file does not say that it is there.</summary>
    public void StartsAnew()
    {
        Drop(mayLeave: false);
        IsBroken = IsBroken && !IsDocument;
    }

    /// <summary>
    /// Whether the page may go, by its own question about what nobody saved. A page that has one comes to the front, where it can be answered; one that
    /// breaks meanwhile has nothing left to ask for. Of one that is loaded anew meanwhile nobody has answered, so the tab stays. Asked twice, it is one question, which comes to the front again.
    /// </summary>
    public Task<bool> MayLeaveAsync()
    {
        if (page is not { } asked)
        {
            return Task.FromResult(true);
        }

        if (asked.Question is { IsCompleted: false } open)
        {
            // Somebody went to another tab without answering. Left behind, it would make the button they press now a dead one.
            tabs.Activate(this);
            return open;
        }

        return asked.Question = AskAsync(asked);
    }

    /// <returns>False without a page that could go.</returns>
    internal bool GoTo(string address)
    {
        page?.Page.GoTo(address);
        return page is not null;
    }

    internal void Show(bool show)
    {
        IsShown = show;
        page?.Live.Show(show);
    }

    internal void PermissionsChanged() => HasOldPermissions = page is not null;

    internal void Close()
    {
        closed = true;
        Document = null;
        Show(false);
        Drop(mayLeave: true);
    }

    private async Task<bool> AskAsync(AttachedPage asked)
    {
        try
        {
            var answer = asked.Page.MayLeaveAsync();
            if (!answer.IsCompleted)
            {
                tabs.Activate(this);
                await Task.WhenAny(answer, asked.Gone.Task);
            }

            return asked.Gone.Task.IsCompleted ? await asked.Gone.Task : await answer;
        }
        catch (Exception exception)
        {
            // Such a page cannot answer any better than a broken one, and a tab nobody can close would keep the program open too.
            tabs.CannotAsk(exception);
            return true;
        }
    }

    /// <param name="mayLeave">What becomes of a question of the page that nobody has answered.</param>
    private void Drop(bool mayLeave)
    {
        if (page is { } gone)
        {
            page = null;
            // The scope it came from ends when the web view says so; until then it must not hear of anything any more.
            gone.Live.Dispose();
            gone.Gone.TrySetResult(mayLeave);
            HasOldPermissions = false;
        }
    }

    private sealed class AttachedPage(ITabPage page, TabLiveTransport live)
    {
        public ITabPage Page { get; } = page;

        public TabLiveTransport Live { get; } = live;

        public TaskCompletionSource<bool> Gone { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<bool>? Question { get; set; }
    }
}

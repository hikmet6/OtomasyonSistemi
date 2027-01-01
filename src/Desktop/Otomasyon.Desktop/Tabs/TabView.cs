using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Otomasyon.Desktop.Core.Tabs;

namespace Otomasyon.Desktop.Tabs;

/// <summary>A screen that is to open in another tab: in front, or behind the one the person is in.</summary>
public sealed record TabLink(string Address, bool Behind);

/// <summary>
/// The inside of a tab: one page of ours in a web view of its own. Used on the UI thread. It is shown and hidden with <see cref="UIElement.Visibility"/>,
/// "Collapsed" being hidden; a page loads and goes on hidden too. The web view is a window of its own, so nothing of WPF can be drawn over it.
/// Its events come when the web view's own are over, so a window that waits for an answer may be opened in them.
/// </summary>
public sealed class TabView : Decorator, ITabView, IPageOwner
{
    private readonly WebEnvironment environment;
    private readonly IServiceProvider services;
    private readonly ITabFrame frame;
    private readonly ILogger log;
    private PageHost? page;
    private Task? reloading;
    private bool closed;

    /// <summary>Starts the page at the tab's address, as soon as the element stands in a window.</summary>
    /// <param name="services">Every load of the page gets a scope of its own made from these. They need <see cref="ServiceCollectionExtensions.AddTabViews"/>.</param>
    public TabView(WebEnvironment environment, IServiceProvider services, ITabFrame frame)
    {
        this.environment = environment;
        this.services = services;
        this.frame = frame;
        log = services.GetRequiredService<ILogger<TabView>>();
        IsVisibleChanged += (_, _) =>
        {
            ShowPage();
            UIElementAutomationPeer.FromElement(this)?.ResetChildrenCache();
        };
        _ = StartAsync();
    }

    /// <summary>The page's title, as it changes. It passes through the bare address and the title of the host page first.</summary>
    public event Action<string>? TitleChanged;

    /// <summary>A link of the page asks for another tab.</summary>
    public event Action<TabLink>? OpenRequested;

    /// <summary><see cref="Problem"/> has changed.</summary>
    public event Action? ProblemChanged;

    /// <summary><see cref="IsStarting"/> has changed.</summary>
    public event Action? StartingChanged;

    /// <summary>
    /// Why the tab shows no living page; null while it does, or is on the way to its first. What was wrong with the page before stands here until the new
    /// one is drawn.
    /// </summary>
    public TabProblem? Problem { get; private set; }

    /// <summary>Whether a page is on its way: from the start, also of one that is loaded anew, to its first picture or to what keeps it from coming.</summary>
    public bool IsStarting { get; private set; } = true;

    FrameworkElement ITabView.Element => this;

    /// <summary>The keyboard goes to the page, to the field that had it there last.</summary>
    public void TakeFocus() => page?.View.Focus();

    /// <summary>Puts the page over those of the other tabs, which stand in the same place.</summary>
    public void StandOver() => page?.View.StandOver();

    /// <summary>Ends when a page that is shown again is drawn, and at once where there is none. One that hangs draws nothing: for it this may never end.</summary>
    public Task SeenAsync() => page?.SeenAsync() ?? Task.CompletedTask;

    /// <summary>
    /// Loads the page anew at the address the tab has now, in every state: with a new scope, a new web view and, where it ended, a new browser. What was
    /// typed is lost. Ends when the new page is on its way or cannot start; asked again before that, it is the same one.
    /// </summary>
    public Task ReloadAsync() => reloading is { IsCompleted: false } ? reloading : reloading = StartAnewAsync();

    /// <summary>Ends the page and its web view in every state, after a few seconds at the most. Asks nobody; the frame has asked about unsaved changes.</summary>
    public Task CloseAsync()
    {
        closed = true;
        return EndPageAsync();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private Task StartAsync()
    {
        page = new PageHost(environment, services, frame, this, log);
        ShowPage();
        Child = page.View;
        return page.StartAsync();
    }

    /// <summary>While it starts, the control looks at its own visibility and at nobody's above it: the page of a hidden tab would believe that it is seen.</summary>
    private void ShowPage()
    {
        if (page is not null)
        {
            page.View.Visibility = IsVisible ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private async Task StartAnewAsync()
    {
        // The person was in the page, where the button for this is: the keyboard goes to what comes in its place.
        var focused = page is { View.IsFocused: true };
        frame.StartsAnew();
        Starts(true);
        await EndPageAsync();
        if (closed)
        {
            return;
        }

        var starting = StartAsync();
        // The end of the old one may have taken seconds. Somebody who went to another program meanwhile types there.
        if (focused && Window.GetWindow(this) is { IsActive: true })
        {
            TakeFocus();
        }

        await starting;
    }

    private async Task EndPageAsync()
    {
        // Out of the window first: WPF holds on to a control that is disposed in it.
        Child = null;
        if (page is { } last)
        {
            await last.CloseAsync();
        }
    }

    /// <summary>Hidden it has no size of its own. All tabs stand in the same place and fill it, so it is that of what holds them.</summary>
    Size IPageOwner.Room => (VisualTreeHelper.GetParent(this) as UIElement)?.RenderSize ?? default;

    void IPageOwner.Titled(string title) => TitleChanged?.Invoke(title);

    void IPageOwner.Opens(TabLink link) => OpenRequested?.Invoke(link);

    void IPageOwner.StartsAnew() => _ = ReloadAsync();

    void IPageOwner.Stands(TabProblem? problem)
    {
        if (closed)
        {
            return;
        }

        if (Problem != problem)
        {
            Problem = problem;
            ProblemChanged?.Invoke();
        }

        Starts(false);
    }

    private void Starts(bool starting)
    {
        if (IsStarting != starting)
        {
            IsStarting = starting;
            StartingChanged?.Invoke();
        }
    }

    /// <summary>
    /// Nothing by itself: a screen reader comes to what is in it. Hidden it has nothing in it, or the window of the page, which is there all the time, would be
    /// an empty text without a name for each tab.
    /// </summary>
    private sealed class Peer(TabView view) : FrameworkElementAutomationPeer(view)
    {
        protected override List<AutomationPeer>? GetChildrenCore() => view.IsVisible ? base.GetChildrenCore() : null;

        protected override bool IsControlElementCore() => false;

        protected override bool IsContentElementCore() => false;
    }
}

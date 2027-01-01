using System.Windows;
using Otomasyon.Desktop.Core.Tabs;
using Otomasyon.Desktop.Tabs;
using Otomasyon.Desktop.Tests.Core;

namespace Otomasyon.Desktop.Tests.Shell;

/// <summary>The inside of a tab without a browser. It does what the test says, as <see cref="TabView"/> does it, and writes down what the frame asks of it.</summary>
internal sealed class StandInPage : FrameworkElement, ITabView
{
    private readonly WorkspaceTab tab;
    private readonly IServiceProvider services;

    public StandInPage(WorkspaceTab tab, IServiceProvider services)
    {
        this.tab = tab;
        this.services = services;
        // As a web view is.
        Focusable = true;
    }

    public event Action<string>? TitleChanged;

    public event Action<TabLink>? OpenRequested;

    public event Action? ProblemChanged;

    public event Action? StartingChanged;

    public FrameworkElement Element => this;

    public WorkspaceTab Tab => tab;

    public TabProblem? Problem { get; private set; }

    public bool IsStarting { get; private set; } = true;

    /// <summary>How often the keyboard was sent to it.</summary>
    public int Focused { get; private set; }

    public int Reloads { get; private set; }

    public bool Closed { get; private set; }

    /// <summary>A page that takes its time to be drawn when it is shown; null draws it at once.</summary>
    public TaskCompletionSource? Drawing { get; set; }

    /// <summary>How often it was put over the others.</summary>
    public int Raised { get; private set; }

    /// <summary>A page that takes its time to end; null ends it at once.</summary>
    public TaskCompletionSource? Ending { get; set; }

    /// <summary>The page is drawn.</summary>
    public FakePage Arrive()
    {
        var page = FakePage.Load(tab, services);
        Stand(null);
        return page;
    }

    public void Stand(TabProblem? problem)
    {
        if (Problem != problem)
        {
            Problem = problem;
            ProblemChanged?.Invoke();
        }

        Start(false);
    }

    public void Call(string title) => TitleChanged?.Invoke(title);

    public void Ask(string address, bool behind) => OpenRequested?.Invoke(new TabLink(address, behind));

    public void TakeFocus() => Focused++;

    public void StandOver() => Raised++;

    public Task SeenAsync() => Drawing?.Task ?? Task.CompletedTask;

    public Task ReloadAsync()
    {
        Reloads++;
        tab.StartsAnew();
        Start(true);
        return Task.CompletedTask;
    }

    public Task CloseAsync()
    {
        Closed = true;
        return Ending?.Task ?? Task.CompletedTask;
    }

    private void Start(bool starting)
    {
        if (IsStarting != starting)
        {
            IsStarting = starting;
            StartingChanged?.Invoke();
        }
    }
}

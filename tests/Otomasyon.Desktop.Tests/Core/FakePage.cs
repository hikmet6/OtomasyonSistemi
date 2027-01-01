using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Desktop.Core.Tabs;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Live;

namespace Otomasyon.Desktop.Tests.Core;

/// <summary>The page of a tab without a web view: it has a scope of its own, attaches itself and asks before it moves, as the real one does.</summary>
internal sealed class FakePage : ITabPage, IAsyncDisposable
{
    private readonly ITabFrame tab;
    private readonly AsyncServiceScope scope;

    private FakePage(ITabFrame tab, AsyncServiceScope scope)
    {
        this.tab = tab;
        this.scope = scope;
        Address = tab.Address;
    }

    public IServiceProvider Services => scope.ServiceProvider;

    public string Address { get; private set; }

    /// <summary>What the tab sent the page to.</summary>
    public List<string> SentTo { get; } = [];

    public int Questions { get; private set; }

    /// <summary>The question that is on the screen, for a page with changes nobody saved; null asks none.</summary>
    public TaskCompletionSource<bool>? Unsaved { get; set; }

    /// <summary>How often its screens were told to read everything again.</summary>
    public int Reads { get; private set; }

    public int Signals { get; private set; }

    /// <summary>Loads the page in the tab; a tab that has one already gets another, as after a crash.</summary>
    public static FakePage Load(WorkspaceTab tab, IServiceProvider services)
    {
        var page = new FakePage(tab, services.CreateAsyncScope());
        tab.Titled("0.0.0.1/" + tab.Address);
        tab.Titled("Otomasyon");
        page.tab.Attach(page, page.Services);
        page.Services.GetRequiredService<LiveUpdates>().Subscribe([LiveTopic.Stock], signal =>
        {
            _ = signal.Wide ? page.Reads++ : page.Signals++;
            return Task.CompletedTask;
        });
        return page;
    }

    /// <summary>A link, or a move by the page's own code.</summary>
    /// <returns>Whether the page went there.</returns>
    public bool Move(string address)
    {
        if (!tab.Follow(address))
        {
            return false;
        }

        Go(address);
        return true;
    }

    public void GoTo(string address)
    {
        SentTo.Add(address);
        Go(address);
    }

    public Task<bool> MayLeaveAsync()
    {
        Questions++;
        return Unsaved?.Task ?? Task.FromResult(true);
    }

    public ValueTask DisposeAsync() => scope.DisposeAsync();

    /// <summary>Where the page is when it is there, whoever wanted it.</summary>
    public void Go(string address)
    {
        Address = address;
        tab.Went(address);
    }
}

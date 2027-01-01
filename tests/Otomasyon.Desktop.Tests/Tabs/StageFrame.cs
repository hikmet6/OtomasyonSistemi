using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Desktop.Core.Tabs;

namespace Otomasyon.Desktop.Tests.Tabs;

/// <summary>A stand-in for the tab of the core. It writes down what it is told, and a test can do something at each.</summary>
internal sealed class StageFrame(string address = "/bildirimler") : ITabFrame
{
    public string Address { get; set; } = address;

    public ITabPage? Page { get; private set; }

    /// <summary>One for each load of the page, in order.</summary>
    public List<TabStage.Trace> Loads { get; } = [];

    public List<string> Heard { get; } = [];

    public Action? OnAttach { get; init; }

    public Func<string, bool> OnFollow { get; init; } = _ => true;

    public Action<string>? OnWent { get; init; }

    public void Attach(ITabPage page, IServiceProvider services)
    {
        Loads.Add(services.GetRequiredService<TabStage.Trace>());
        Heard.Add("attach");
        OnAttach?.Invoke();
        Page = page;
    }

    public bool Follow(string address)
    {
        Heard.Add("follow " + address);
        return OnFollow(address);
    }

    public void Went(string address)
    {
        Heard.Add("went " + address);
        Address = address;
        OnWent?.Invoke(address);
    }

    public void StartsAnew() => Heard.Add("starts anew");
}

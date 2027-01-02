using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Web.Ui;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Preferences;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Under which name and in which words the browser keeps the last chosen location: every device holds one already, so a change
/// here would lose it. The label page's settings are in <see cref="LabelSizeTests"/>. Pure.
/// </summary>
public sealed class RememberedChoicesTests
{
    private static readonly Guid Depo = Guid.NewGuid();
    private static readonly Guid Magaza = Guid.NewGuid();

    [Fact]
    public async Task The_location_is_kept_as_its_id_or_as_none()
    {
        var browser = new Browser();
        await using var screen = Open(browser);
        var location = screen.Service<LocationPreference>();

        location.Remember(Depo);
        Assert.Equal(("otomasyon.lokasyon", Depo.ToString()), Assert.Single(browser.Kept));
        Assert.Equal(Depo, await location.InitialAsync([Depo, Magaza]));

        location.Remember(null);
        Assert.Equal(("otomasyon.lokasyon", "none"), Assert.Single(browser.Kept));
        Assert.Null(await location.InitialAsync([Depo, Magaza]));
    }

    [Fact]
    public async Task A_browser_that_refuses_to_keep_anything_starts_at_the_devices_location_until_another_one_is_chosen()
    {
        await using var screen = Open(new Browser { Refuses = true });
        var location = screen.Service<LocationPreference>();
        Assert.Equal(Magaza, await location.InitialAsync([Depo, Magaza]));

        location.Remember(Depo);

        Assert.Equal(Depo, await location.InitialAsync([Depo, Magaza]));
    }

    /// <summary>The store takes no refusal upon itself: what one means is the screen's to say.</summary>
    [Fact]
    public async Task The_browsers_refusal_reaches_whoever_reads_or_writes()
    {
        await using var screen = Open(new Browser { Refuses = true });
        var store = screen.Service<IPreferenceStore>();

        await Assert.ThrowsAsync<JSException>(() => store.ReadAsync("otomasyon.deneme"));
        await Assert.ThrowsAsync<JSException>(() => store.WriteAsync("otomasyon.deneme", "1"));
    }

    /// <summary>The desktop app: its web view forgets everything when the program ends.</summary>
    [Fact]
    public async Task A_host_with_a_store_of_its_own_keeps_nothing_in_the_browser()
    {
        var browser = new Browser();
        var own = new HostStore();
        await using var screen = ComponentRenderer.Create(services =>
        {
            services.AddSingleton<IPreferenceStore>(own);
            services.AddOtomasyonUi();
            AddClients(services, browser);
        });
        var location = screen.Service<LocationPreference>();

        location.Remember(Depo);

        Assert.Equal(("otomasyon.lokasyon", Depo.ToString()), Assert.Single(own.Kept.Select(entry => (entry.Key, entry.Value))));
        Assert.Equal(Depo, await location.InitialAsync([Depo, Magaza]));
        Assert.Empty(browser.Kept);
    }

    private static ComponentRenderer Open(Browser browser) => ComponentRenderer.CreateFor([], services => AddClients(services, browser));

    private static void AddClients(IServiceCollection services, Browser browser)
    {
        services.AddSingleton<IJSRuntime>(browser);
        services.AddSingleton(Fake.Of<ISearchClient>((_, _) =>
            Task.FromResult<object>(ApiResult<CurrentDeviceResponse>.Success(new CurrentDeviceResponse(Guid.NewGuid(), "Tezgâh", default, Magaza)))));
    }

    private sealed class HostStore : IPreferenceStore
    {
        public Dictionary<string, string> Kept { get; } = [];

        public Task<string?> ReadAsync(string key) => Task.FromResult(Kept.GetValueOrDefault(key));

        public Task WriteAsync(string key, string text)
        {
            Kept[key] = text;
            return Task.CompletedTask;
        }
    }

    private sealed class Browser : IJSRuntime
    {
        private readonly Dictionary<string, string> kept = [];

        /// <summary>As in a private window of some browsers.</summary>
        public bool Refuses { get; init; }

        public IEnumerable<(string Name, string Text)> Kept => kept.Select(entry => (entry.Key, entry.Value));

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => InvokeAsync<TValue>(identifier, default, args);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            if (Refuses)
            {
                throw new JSException("Depolama kapalı");
            }

            switch (identifier)
            {
                case "localStorage.getItem":
                    return ValueTask.FromResult((TValue)(object?)kept.GetValueOrDefault((string)args!.Single()!)!);
                case "localStorage.setItem":
                    kept[(string)args![0]!] = (string)args[1]!;
                    return ValueTask.FromResult<TValue>(default!);
                default:
                    throw new InvalidOperationException($"Not expected here: {identifier}.");
            }
        }
    }
}

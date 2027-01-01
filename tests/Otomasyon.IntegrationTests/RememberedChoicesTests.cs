using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Web.Ui.Identity;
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

        await location.RememberAsync(Depo);
        Assert.Equal(("otomasyon.lokasyon", Depo.ToString()), Assert.Single(browser.Kept));
        Assert.Equal(Depo, await location.InitialAsync([Depo, Magaza]));

        await location.RememberAsync(null);
        Assert.Equal(("otomasyon.lokasyon", "none"), Assert.Single(browser.Kept));
        Assert.Null(await location.InitialAsync([Depo, Magaza]));
    }

    [Fact]
    public async Task A_browser_that_refuses_to_keep_anything_starts_at_the_devices_location()
    {
        await using var screen = Open(new Browser { Refuses = true });
        var location = screen.Service<LocationPreference>();

        await location.RememberAsync(Depo);

        Assert.Equal(Magaza, await location.InitialAsync([Depo, Magaza]));
    }

    private static ComponentRenderer Open(Browser browser) => ComponentRenderer.CreateFor([], services =>
    {
        services.AddSingleton<IJSRuntime>(browser);
        services.AddSingleton(Fake.Of<ISearchClient>((_, _) =>
            Task.FromResult<object>(ApiResult<CurrentDeviceResponse>.Success(new CurrentDeviceResponse(Guid.NewGuid(), "Tezgâh", default, Magaza)))));
    });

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

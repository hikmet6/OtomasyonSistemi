using Microsoft.JSInterop;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Preferences;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The location a screen starts at (issue 08, used by the stock forms of 11): the one chosen last on this browser, else the
/// device's. "All locations" is a choice of the search screens; a stock form, which needs one location, then starts at the
/// device's (browser check B2). Pure.
/// </summary>
public sealed class LocationPreferenceTests
{
    private static readonly Guid Depo = Guid.NewGuid();
    private static readonly Guid Magaza = Guid.NewGuid();

    [Fact]
    public async Task A_stock_form_starts_at_the_devices_location_when_all_locations_was_chosen_on_search()
    {
        var preference = new LocationPreference(new Storage("none"), new Device(Magaza));

        Assert.Null(await preference.InitialAsync([Depo, Magaza]));
        Assert.Equal(Magaza, await preference.InitialAsync([Depo, Magaza], allowAll: false));
    }

    [Fact]
    public async Task The_last_chosen_location_wins_and_one_not_offered_falls_back_to_the_device()
    {
        Assert.Equal(Depo, await new LocationPreference(new Storage(Depo.ToString()), new Device(Magaza)).InitialAsync([Depo, Magaza], allowAll: false));
        Assert.Equal(Magaza, await new LocationPreference(new Storage(Guid.NewGuid().ToString()), new Device(Magaza)).InitialAsync([Depo, Magaza], allowAll: false));
        Assert.Null(await new LocationPreference(new Storage(null), new Device(Guid.NewGuid())).InitialAsync([Depo, Magaza], allowAll: false));
    }

    [Fact]
    public void Remembering_a_choice_tells_the_listeners_and_needs_none()
    {
        var preference = new LocationPreference(new Storage(null), new Device(Magaza));
        preference.Remember(Depo);

        var heard = new List<Guid?>();
        preference.Changed += heard.Add;
        preference.Remember(Magaza);
        preference.Remember(null);

        Assert.Equal([Magaza, null], heard);
    }

    [Fact]
    public void A_refused_store_still_tells_the_listeners()
    {
        var preference = new LocationPreference(new RefusingStorage(), new Device(Magaza));
        Guid? heard = Guid.Empty;
        preference.Changed += branch => heard = branch;

        preference.Remember(Depo);

        Assert.Equal(Depo, heard);
    }

    /// <summary>A browser that is slow to keep a choice, never answers or fails holds nobody up: whoever follows the choice hears of it at once.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(typeof(JSException))]
    [InlineData(typeof(InvalidOperationException))]
    public void The_listeners_hear_of_a_choice_before_it_is_kept(Type? failure)
    {
        var storing = new TaskCompletionSource();
        var preference = new LocationPreference(new SlowStore { Writing = storing.Task }, new Device(Magaza));
        var heard = new List<Guid?>();
        preference.Changed += heard.Add;

        preference.Remember(Depo);
        Assert.Equal([Depo], heard);
        if (failure is not null)
        {
            storing.SetException(Refusal(failure));
        }

        preference.Remember(null);
        Assert.Equal([Depo, null], heard);
    }

    /// <summary>A screen opened right after a choice starts there, while the browser still keeps it and when it refused to.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(typeof(JSException))]
    [InlineData(typeof(InvalidOperationException))]
    public async Task A_screen_opened_right_after_a_choice_starts_there(Type? failure)
    {
        var storing = new TaskCompletionSource();
        var store = new SlowStore { Writing = storing.Task };
        store.Kept.Add(Magaza.ToString());
        var preference = new LocationPreference(store, new Device(Magaza));

        preference.Remember(Depo);
        if (failure is not null)
        {
            storing.SetException(Refusal(failure));
        }

        Assert.Equal(Depo, await preference.InitialAsync([Depo, Magaza]));
        Assert.Equal(Depo, await preference.InitialAsync([Depo, Magaza], allowAll: false));

        preference.Remember(null);
        Assert.Null(await preference.InitialAsync([Depo, Magaza]));
        Assert.Equal(Magaza, await preference.InitialAsync([Depo, Magaza], allowAll: false));
    }

    /// <summary>Two tabs of a browser keep one location: a choice that is kept gives way to one made after it in the other tab.</summary>
    [Fact]
    public async Task A_choice_that_is_kept_gives_way_to_a_later_one_of_another_tab()
    {
        var storing = new TaskCompletionSource();
        var store = new SlowStore { Writing = storing.Task };
        var preference = new LocationPreference(store, new Device(Magaza));
        preference.Remember(Depo);
        storing.SetResult();
        await UntilAsync(() => Task.FromResult(store.Kept.Count == 1));
        store.Kept.Add(Magaza.ToString()); // the other tab

        await UntilAsync(async () => await preference.InitialAsync([Depo, Magaza]) == Magaza);
    }

    /// <summary>The first of two quick choices takes longer to be kept, or never is: what is there in the end is the last one.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(typeof(JSException))]
    [InlineData(typeof(InvalidOperationException))]
    public async Task The_last_of_two_quick_choices_is_the_one_kept(Type? failure)
    {
        var first = new TaskCompletionSource();
        var store = new SlowStore { Writing = first.Task };
        var preference = new LocationPreference(store, new Device(Magaza));
        preference.Remember(Depo);
        store.Writing = Task.CompletedTask;
        preference.Remember(Magaza);
        if (failure is null)
        {
            first.SetResult();
        }
        else
        {
            first.SetException(Refusal(failure));
        }

        await UntilAsync(() => Task.FromResult(store.Kept.Count == (failure is null ? 2 : 1)));
        Assert.Equal(Magaza.ToString(), store.Kept[^1]);
    }

    private static Exception Refusal(Type failure) => (Exception)Activator.CreateInstance(failure, "Depolama kapalı")!;

    private static async Task UntilAsync(Func<Task<bool>> so)
    {
        for (var i = 0; i < 500 && !await so(); i++)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        Assert.True(await so());
    }

    private sealed class RefusingStorage : IPreferenceStore
    {
        public Task<string?> ReadAsync(string key) => throw new JSException("Depolama kapalı");

        public Task WriteAsync(string key, string text) => throw new JSException("Depolama kapalı");
    }

    private sealed class Storage(string? stored) : IPreferenceStore
    {
        public Task<string?> ReadAsync(string key) => Task.FromResult(stored);

        public Task WriteAsync(string key, string text) => Task.CompletedTask;
    }

    private sealed class Device(Guid branchId) : ISearchClient
    {
        public Task<ApiResult<CurrentDeviceResponse>> GetCurrentDeviceAsync() =>
            Task.FromResult(ApiResult<CurrentDeviceResponse>.Success(new CurrentDeviceResponse(Guid.NewGuid(), "Tezgâh", default, branchId)));

        public Task<ApiResult<SearchResponse>> SearchAsync(SearchQuery query, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<SearchResolveResult>> ResolveAsync(string code, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<ProductSummary>> GetProductAsync(Guid id) => throw new NotSupportedException();
    }
}

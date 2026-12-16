using Microsoft.JSInterop;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Web.Ui.Identity;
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
    public async Task Remembering_a_choice_tells_the_listeners_and_needs_none()
    {
        var preference = new LocationPreference(new Storage(null), new Device(Magaza));
        await preference.RememberAsync(Depo);

        var heard = new List<Guid?>();
        preference.Changed += heard.Add;
        await preference.RememberAsync(Magaza);
        await preference.RememberAsync(null);

        Assert.Equal([Magaza, null], heard);
    }

    [Fact]
    public async Task A_refused_store_still_tells_the_listeners()
    {
        var preference = new LocationPreference(new RefusingStorage(), new Device(Magaza));
        Guid? heard = Guid.Empty;
        preference.Changed += branch => heard = branch;

        await preference.RememberAsync(Depo);

        Assert.Equal(Depo, heard);
    }

    private sealed class RefusingStorage : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => throw new JSException("Depolama kapalı");

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            InvokeAsync<TValue>(identifier, args);
    }

    private sealed class Storage(string? stored) : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => ValueTask.FromResult((TValue)(object?)stored!);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            InvokeAsync<TValue>(identifier, args);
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

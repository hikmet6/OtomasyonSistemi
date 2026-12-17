using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Favorites;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Navigation;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The stars' state (issue 16b, K4): loaded once per user, changed at once on a tap and put back if the server refuses,
/// a second tap ignored while the first is on its way, the server's limit message shown. Pure, with a fake client.
/// </summary>
public sealed class FavoritesStateTests
{
    private static readonly ScreenEntry StockEntry = ScreenCatalog.Find("stok-giris")!;

    [Fact]
    public async Task The_favorites_are_loaded_once_for_a_user_and_again_for_another()
    {
        var client = new FakeFavorites([new FavoriteItem(FavoriteKind.Screen, "stok-giris")]);
        var state = new FavoritesState(client);

        await Task.WhenAll(state.EnsureLoadedAsync("ayse"), state.EnsureLoadedAsync("ayse"));
        await state.EnsureLoadedAsync("ayse");
        Assert.Equal(1, client.Reads);
        Assert.True(state.IsFavorite(StockEntry));

        client.Stored.Clear();
        await state.EnsureLoadedAsync("mehmet");
        Assert.Equal(2, client.Reads);
        Assert.False(state.IsFavorite(StockEntry));
    }

    [Fact]
    public async Task A_star_whose_call_broke_is_put_back_and_can_be_tapped_again()
    {
        var client = new FakeFavorites([]) { Gate = new TaskCompletionSource() };
        var state = new FavoritesState(client);
        await state.EnsureLoadedAsync("ayse");

        var tap = state.ToggleAsync(StockEntry);
        client.Gate.SetException(new InvalidOperationException("kırıldı"));

        Assert.Equal(FavoriteLists.SaveFailed, await tap);
        Assert.False(state.IsBusy(StockEntry));
        Assert.False(state.IsFavorite(StockEntry));
    }

    [Fact]
    public async Task Hidden_favorites_are_removed_on_request()
    {
        FavoriteItem[] hidden = [new(FavoriteKind.Screen, "kaldirilan-ekran"), new(FavoriteKind.Report, "stok-durumu")];
        var client = new FakeFavorites([new FavoriteItem(FavoriteKind.Screen, "urun-ara"), .. hidden]);
        var state = new FavoritesState(client);
        await state.EnsureLoadedAsync("ayse");

        Assert.Null(await state.RemoveAllAsync(hidden));

        Assert.Equal([new FavoriteItem(FavoriteKind.Screen, "urun-ara")], client.Stored);
        Assert.Equal([new FavoriteItem(FavoriteKind.Screen, "urun-ara")], state.Items);
    }

    [Fact]
    public async Task A_hidden_favorite_the_server_keeps_stays_with_the_servers_message()
    {
        FavoriteItem[] hidden = [new(FavoriteKind.Screen, "kaldirilan-ekran")];
        var client = new FakeFavorites(hidden);
        var state = new FavoritesState(client);
        await state.EnsureLoadedAsync("ayse");
        client.Refusal = "Kaldırılamadı.";

        Assert.Equal("Kaldırılamadı.", await state.RemoveAllAsync(hidden));

        Assert.Equal(hidden, state.Items);
    }

    [Fact]
    public async Task A_tap_answered_after_another_user_signed_in_leaves_their_list_alone()
    {
        var client = new FakeFavorites([new FavoriteItem(FavoriteKind.Screen, "stok-giris")]) { Gate = new TaskCompletionSource(), Refusal = "Kaydedilemedi." };
        var state = new FavoritesState(client);
        await state.EnsureLoadedAsync("ayse");
        var tap = state.ToggleAsync(StockEntry);

        client.Stored.Clear();
        client.Stored.Add(new FavoriteItem(FavoriteKind.Screen, "urun-ara"));
        await state.EnsureLoadedAsync("mehmet");
        client.Gate.SetResult();

        Assert.Null(await tap);
        Assert.Equal([new FavoriteItem(FavoriteKind.Screen, "urun-ara")], state.Items);
    }

    [Fact]
    public async Task A_tap_shows_at_once_and_stays_when_the_server_agrees()
    {
        var client = new FakeFavorites([]) { Gate = new TaskCompletionSource() };
        var state = new FavoritesState(client);
        await state.EnsureLoadedAsync("ayse");
        var changes = 0;
        state.Changed += () => changes++;

        var tap = state.ToggleAsync(StockEntry);
        Assert.True(state.IsFavorite(StockEntry));
        Assert.True(state.IsBusy(StockEntry));
        client.Gate.SetResult();

        Assert.Null(await tap);
        Assert.True(state.IsFavorite(StockEntry));
        Assert.False(state.IsBusy(StockEntry));
        Assert.Equal([new FavoriteItem(FavoriteKind.Screen, "stok-giris")], state.Items);
        Assert.True(changes >= 2);
    }

    [Fact]
    public async Task A_refused_tap_is_put_back_with_the_servers_message()
    {
        var client = new FakeFavorites([]) { Refusal = FavoriteRules.LimitMessage };
        var state = new FavoritesState(client);
        await state.EnsureLoadedAsync("ayse");

        var message = await state.ToggleAsync(StockEntry);

        Assert.Equal(FavoriteRules.LimitMessage, message);
        Assert.False(state.IsFavorite(StockEntry));
        Assert.Empty(state.Items);
    }

    [Fact]
    public async Task Removing_a_star_that_fails_puts_it_back_in_its_place()
    {
        var client = new FakeFavorites([new FavoriteItem(FavoriteKind.Screen, "urun-ara"), new FavoriteItem(FavoriteKind.Screen, "stok-giris"),
            new FavoriteItem(FavoriteKind.Screen, "sayim")]);
        var state = new FavoritesState(client);
        await state.EnsureLoadedAsync("ayse");
        client.Refusal = "Sunucuya ulaşılamadı.";

        var message = await state.ToggleAsync(StockEntry);

        Assert.Equal("Sunucuya ulaşılamadı.", message);
        Assert.Equal(["urun-ara", "stok-giris", "sayim"], state.Items.Select(i => i.Key));
    }

    [Fact]
    public async Task A_second_tap_while_the_first_is_on_its_way_is_ignored()
    {
        var client = new FakeFavorites([]) { Gate = new TaskCompletionSource() };
        var state = new FavoritesState(client);
        await state.EnsureLoadedAsync("ayse");

        var first = state.ToggleAsync(StockEntry);
        var second = await state.ToggleAsync(StockEntry);
        client.Gate.SetResult();
        await first;

        Assert.Null(second);
        Assert.Equal(1, client.Writes);
        Assert.True(state.IsFavorite(StockEntry));
    }

    [Fact]
    public async Task A_report_is_written_as_a_report()
    {
        var client = new FakeFavorites([]);
        var state = new FavoritesState(client);
        await state.EnsureLoadedAsync("ayse");

        await state.ToggleAsync(ScreenCatalog.Find("hareketler")!);

        Assert.Equal([new FavoriteItem(FavoriteKind.Report, "hareketler")], client.Stored);
    }

    [Fact]
    public async Task A_failed_load_is_told_and_tried_again_next_time()
    {
        var client = new FakeFavorites([new FavoriteItem(FavoriteKind.Screen, "stok-giris")]) { LoadRefusal = "Sunucuya ulaşılamadı." };
        var state = new FavoritesState(client);

        await state.EnsureLoadedAsync("ayse");
        Assert.Equal("Sunucuya ulaşılamadı.", state.LoadError);
        Assert.False(state.IsFavorite(StockEntry));

        client.LoadRefusal = null;
        await state.EnsureLoadedAsync("ayse");
        Assert.Null(state.LoadError);
        Assert.True(state.IsFavorite(StockEntry));
    }

    private sealed class FakeFavorites(IEnumerable<FavoriteItem> stored) : IFavoritesClient
    {
        public List<FavoriteItem> Stored { get; } = [.. stored];

        public int Reads { get; private set; }

        public int Writes { get; private set; }

        public TaskCompletionSource? Gate { get; set; }

        public string? Refusal { get; set; }

        public string? LoadRefusal { get; set; }

        public async Task<ApiResult<FavoritesResponse>> GetAsync()
        {
            Reads++;
            await Task.Yield();
            return LoadRefusal is { } refusal ? ApiResult<FavoritesResponse>.Failed([refusal]) : ApiResult<FavoritesResponse>.Success(new([.. Stored]));
        }

        public Task<ApiResult> AddAsync(FavoriteKind kind, string key) => WriteAsync(() => Stored.Add(new(kind, key)));

        public Task<ApiResult> RemoveAsync(FavoriteKind kind, string key) => WriteAsync(() => Stored.Remove(new(kind, key)));

        private async Task<ApiResult> WriteAsync(Action write)
        {
            Writes++;
            if (Gate is { } gate)
            {
                await gate.Task;
            }

            if (Refusal is { } refusal)
            {
                return ApiResult.Failed([refusal]);
            }

            write();
            return ApiResult.Ok;
        }
    }
}

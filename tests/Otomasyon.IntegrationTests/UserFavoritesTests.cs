using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Favori Ekranlar and Favori Raporlar (issue 16b, K3): stored on the server per user, in the order added, at most 24 of
/// each kind. Any signed-in user may keep favorites (no permission of their own); each touches only their own.
/// </summary>
public sealed class UserFavoritesTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Favorites_are_listed_in_the_order_they_were_added()
    {
        using var client = await UserAsync("fav.sira");

        await PutOkAsync(client, "screen", "stok-giris");
        await PutOkAsync(client, "report", "stok-durumu");
        await PutOkAsync(client, "screen", "urun-ara");

        Assert.Equal(
            [new FavoriteItem(FavoriteKind.Screen, "stok-giris"), new FavoriteItem(FavoriteKind.Report, "stok-durumu"), new FavoriteItem(FavoriteKind.Screen, "urun-ara")],
            await ListAsync(client));
    }

    [Fact]
    public async Task Adding_twice_keeps_one_row()
    {
        using var client = await UserAsync("fav.cift");

        await PutOkAsync(client, "screen", "sayim");
        await PutOkAsync(client, "screen", "sayim");

        Assert.Equal([new FavoriteItem(FavoriteKind.Screen, "sayim")], await ListAsync(client));
    }

    [Fact]
    public async Task A_favorite_is_removed_and_removing_a_missing_one_is_no_error()
    {
        using var client = await UserAsync("fav.sil");
        await PutOkAsync(client, "screen", "sayim");
        await PutOkAsync(client, "report", "sayim");

        using var removed = await client.DeleteAsync("/api/me/favorites/screen/sayim", Ct);
        using var missing = await client.DeleteAsync("/api/me/favorites/screen/olmayan", Ct);

        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, missing.StatusCode);
        Assert.Equal([new FavoriteItem(FavoriteKind.Report, "sayim")], await ListAsync(client));
    }

    [Fact]
    public async Task At_most_24_of_each_kind()
    {
        using var client = await UserAsync("fav.sinir");
        for (var i = 1; i <= FavoriteRules.MaxPerKind; i++)
        {
            await PutOkAsync(client, "screen", $"ekran-{i}");
        }

        using var over = await client.PutAsync("/api/me/favorites/screen/ekran-25", null, Ct);
        using var again = await client.PutAsync("/api/me/favorites/screen/ekran-3", null, Ct);
        using var report = await client.PutAsync("/api/me/favorites/report/stok-durumu", null, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, over.StatusCode);
        Assert.Contains("En çok 24 favori ekleyebilirsiniz.", await over.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(HttpStatusCode.OK, report.StatusCode);
        var items = await ListAsync(client);
        Assert.Equal(FavoriteRules.MaxPerKind, items.Count(i => i.Kind == FavoriteKind.Screen));
        Assert.DoesNotContain(new FavoriteItem(FavoriteKind.Screen, "ekran-25"), items);
    }

    [Fact]
    public async Task Stars_added_at_once_at_23_never_go_past_24()
    {
        using var client = await UserAsync("fav.yaris");
        for (var i = 1; i < FavoriteRules.MaxPerKind; i++)
        {
            await PutOkAsync(client, "screen", $"ekran-{i}");
        }

        var answers = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => client.PutAsync($"/api/me/favorites/screen/yaris-{i}", null, Ct)));

        Assert.Single(answers, a => a.StatusCode == HttpStatusCode.OK);
        Assert.All(answers.Where(a => a.StatusCode != HttpStatusCode.OK), a => Assert.Equal(HttpStatusCode.BadRequest, a.StatusCode));
        Assert.Equal(FavoriteRules.MaxPerKind, (await ListAsync(client)).Count(i => i.Kind == FavoriteKind.Screen));
        foreach (var answer in answers)
        {
            answer.Dispose();
        }
    }

    [Fact]
    public async Task The_same_star_added_at_once_from_several_devices_is_one_row()
    {
        using var client = await UserAsync("fav.ayni.anda");

        // The lock that failed (1205) took the user's stars one key after the other: a request that waited for the first
        // of them went back for a star written before it, while a newer request held that one and wanted the first. So
        // every round's star sorts before the ones there, and requests keep coming while it is written.
        var expected = new List<FavoriteItem>();
        foreach (var kind in new[] { FavoriteKind.Screen, FavoriteKind.Report })
        {
            for (var round = FavoriteRules.MaxPerKind; round > 0; round--)
            {
                var url = $"/api/me/favorites/{kind.ToString().ToLowerInvariant()}/yildiz-{round:00}";
                var answers = await Task.WhenAll(Enumerable.Range(0, 24).Select(async i =>
                {
                    await Task.Delay(i / 3, Ct);
                    return await client.PutAsync(url, null, Ct);
                }));

                Assert.All(answers, a => Assert.Equal(HttpStatusCode.OK, a.StatusCode));
                expected.Add(new FavoriteItem(kind, $"yildiz-{round:00}"));
                foreach (var answer in answers)
                {
                    answer.Dispose();
                }
            }
        }

        Assert.Equal(expected, await ListAsync(client));
    }

    [Theory]
    [InlineData("page", "stok-durumu")]
    [InlineData("1", "stok-durumu")]
    [InlineData("Screen", "stok-durumu")]
    public async Task An_unknown_kind_is_refused(string kind, string key)
    {
        using var client = await UserAsync($"fav.tur.{kind.ToLowerInvariant()}");

        using var put = await client.PutAsync($"/api/me/favorites/{kind}/{key}", null, Ct);
        using var delete = await client.DeleteAsync($"/api/me/favorites/{kind}/{key}", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, put.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, delete.StatusCode);
        Assert.Empty(await ListAsync(client));
    }

    [Theory]
    [InlineData("Stok-Durumu")]
    [InlineData("stok_durumu")]
    [InlineData("stok%20durumu")]
    [InlineData("stok-durumu%0A")]
    [InlineData("ı")]
    [InlineData("-")]
    [InlineData("---")]
    [InlineData("-stok")]
    [InlineData("stok-")]
    public async Task A_key_outside_the_catalog_alphabet_is_refused(string key)
    {
        using var client = await UserAsync($"fav.anahtar.{Math.Abs(key.GetHashCode(StringComparison.Ordinal)) % 100000}");

        using var put = await client.PutAsync($"/api/me/favorites/screen/{key}", null, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, put.StatusCode);
        Assert.Contains("Favori anahtarı geçersiz.", await put.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_key_longer_than_60_characters_is_refused()
    {
        using var client = await UserAsync("fav.uzun");

        using var sixty = await client.PutAsync($"/api/me/favorites/screen/{new string('a', 60)}", null, Ct);
        using var longer = await client.PutAsync($"/api/me/favorites/screen/{new string('a', 61)}", null, Ct);

        Assert.Equal(HttpStatusCode.OK, sixty.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, longer.StatusCode);
    }

    [Fact]
    public async Task Two_users_neither_see_nor_remove_each_others_favorites()
    {
        using var ayse = await UserAsync("fav.ayse");
        using var mehmet = await UserAsync("fav.mehmet");
        await PutOkAsync(ayse, "screen", "stok-giris");

        var mehmetsList = await ListAsync(mehmet);
        using var removal = await mehmet.DeleteAsync("/api/me/favorites/screen/stok-giris", Ct);

        Assert.Empty(mehmetsList);
        Assert.Equal(HttpStatusCode.NoContent, removal.StatusCode);
        Assert.Equal([new FavoriteItem(FavoriteKind.Screen, "stok-giris")], await ListAsync(ayse));
    }

    [Fact]
    public async Task Without_a_session_the_favorites_answer_401()
    {
        using var anonymous = factory.CreateClient();

        using var list = await anonymous.GetAsync("/api/me/favorites", Ct);
        using var put = await anonymous.PutAsync("/api/me/favorites/screen/sayim", null, Ct);
        using var delete = await anonymous.DeleteAsync("/api/me/favorites/screen/sayim", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, list.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, put.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, delete.StatusCode);
    }

    [Fact]
    public async Task Favorites_work_from_a_phone_without_any_permission_beyond_login()
    {
        using var client = await UserAsync("fav.telefon");

        using var put = await client.SendAsync(OnChannel(HttpMethod.Put, "/api/me/favorites/screen/urun-ara", Channels.Phone), Ct);
        using var list = await client.SendAsync(OnChannel(HttpMethod.Get, "/api/me/favorites", Channels.Phone), Ct);

        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        Assert.Equal([new FavoriteItem(FavoriteKind.Screen, "urun-ara")], (await list.Content.ReadFromJsonAsync<FavoritesResponse>(Ct))!.Items);
    }

    [Fact]
    public async Task A_channel_without_the_login_permission_is_refused()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var user = await TestUsers.CreateAsync(admin, "fav.yalniz.bilgisayar", []);
        using var narrow = await admin.PutAsJsonAsync($"/api/users/{user.Id}/permissions", new SetUserPermissionsRequest(
            [new UserPermissionGrant(IdentityPermissions.Login, Channels.Computer, UserPermissionEffect.Grant)]), Ct);
        Assert.Equal(HttpStatusCode.NoContent, narrow.StatusCode);
        using var client = await factory.SignedInAsync("fav.yalniz.bilgisayar", TestUsers.Password);

        using var fromPhone = await client.SendAsync(OnChannel(HttpMethod.Get, "/api/me/favorites", Channels.Phone), Ct);
        using var fromComputer = await client.GetAsync("/api/me/favorites", Ct);

        Assert.Equal(HttpStatusCode.Forbidden, fromPhone.StatusCode);
        Assert.Equal(HttpStatusCode.OK, fromComputer.StatusCode);
    }

    private async Task<HttpClient> UserAsync(string userName)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (_, client) = await factory.SignedInWithAsync(admin, userName);
        return client;
    }

    private static async Task PutOkAsync(HttpClient client, string kind, string key)
    {
        using var response = await client.PutAsync($"/api/me/favorites/{kind}/{key}", null, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static async Task<IReadOnlyList<FavoriteItem>> ListAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<FavoritesResponse>("/api/me/favorites", Ct))!.Items;

    private static HttpRequestMessage OnChannel(HttpMethod method, string path, Channels channel)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Add(HeaderRequestChannel.Header, channel.ToString());
        return request;
    }
}

using System.Net;
using System.Net.Http.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>Genel Kur (ADR 0032): who enters it and who reads it, what a rate may be, and that entries are only ever added.</summary>
public sealed class GeneralRateTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const string Url = "/api/general-rates";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EnterGeneralRateRequest Entry(string? currency, decimal? rate, string? key = null) => new(key ?? StockOperationTestData.NewKey(), currency, rate);

    private static async Task<GeneralRateInfo> EnteredAsync(HttpClient client, EnterGeneralRateRequest request)
    {
        using var response = await client.PostAsJsonAsync(Url, request, Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<GeneralRateInfo>(Ct))!;
    }

    private static async Task<GeneralRateInfo?> NewestAsync(HttpClient client, string currency) =>
        (await client.GetFromJsonAsync<List<GeneralRateInfo>>(Url, Ct))!.SingleOrDefault(r => r.Currency == currency);

    private static async Task<GeneralRateHistory> HistoryAsync(HttpClient client, string query = "") =>
        (await client.GetFromJsonAsync<GeneralRateHistory>($"{Url}/history{query}", Ct))!;

    [Fact]
    public async Task The_newest_rate_is_open_to_everybody_signed_in_and_the_rest_to_who_manages_the_rates()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await EnteredAsync(admin, Entry("USD", 41.2m));
        var (_, plain) = await factory.SignedInWithAsync(admin, "kur.gorur", OrganizationPermissions.BranchesManage);
        var (_, manager) = await factory.SignedInWithAsync(admin, "kur.yonetir", OrganizationPermissions.RatesManage);
        using var stranger = factory.CreateClient();
        using (plain)
        using (manager)
        {
            Assert.NotNull(await NewestAsync(plain, "USD"));
            using var refused = await plain.PostAsJsonAsync(Url, Entry("USD", 1), Ct);
            using var hidden = await plain.GetAsync($"{Url}/history", Ct);
            using var anonymous = await stranger.GetAsync(Url, Ct);
            Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized), (refused.StatusCode, hidden.StatusCode, anonymous.StatusCode));

            await EnteredAsync(manager, Entry("USD", 41.3m));
            Assert.Equal((41.3m, "Test kur.yonetir"), (await HistoryAsync(manager)).Newest.Where(r => r.Currency == "USD").Select(r => (r.Rate, r.EnteredByName!)).Single());
        }
    }

    [Theory]
    [InlineData("TRY", "41", "currency", "TL için kur yazılmaz.")]
    [InlineData("try", "41", "currency", "TL için kur yazılmaz.")]
    [InlineData("GBP", "41", "currency", "Para birimi USD, EUR olmalı.")]
    [InlineData(null, "41", "currency", "Para birimi USD, EUR olmalı.")]
    [InlineData("USD", null, "rate", MovementRules.RateMessage)]
    [InlineData("USD", "0", "rate", MovementRules.RateMessage)]
    [InlineData("USD", "-1", "rate", MovementRules.RateMessage)]
    [InlineData("USD", "999999.000001", "rate", MovementRules.RateMessage)]
    [InlineData("USD", "41.1234567", "rate", MovementRules.RateMessage)]
    public async Task What_no_price_could_take_as_its_rate_is_refused(string? currency, string? rate, string field, string message)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        decimal? value = rate is null ? null : decimal.Parse(rate, System.Globalization.CultureInfo.InvariantCulture);
        Assert.False(field == "rate" && value is { } given && MovementRules.IsRate(given)); // the same limits as a price's rate

        using var response = await admin.PostAsJsonAsync(Url, Entry(currency, value), Ct);

        Assert.Equal((field, message), await StockOperationTestData.FieldErrorAsync(response));
    }

    [Fact]
    public async Task The_limits_themselves_are_rates_and_every_foreign_currency_has_one()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        foreach (var limit in new[] { 0.000001m, MovementRules.MaxRate })
        {
            Assert.True(MovementRules.IsRate(limit));
            Assert.Equal(limit, (await EnteredAsync(admin, Entry(" eur ", limit))).Rate);
            Assert.Equal(limit, (await NewestAsync(admin, "EUR"))!.Rate);
        }

        Assert.Equal(Currencies.All.Where(c => c != "TRY"), GeneralRateCurrencies.All);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("12345678901234567890123456789012345678901234567890123456789012345")]
    public async Task An_entry_needs_a_key(string key)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        using var response = await admin.PostAsJsonAsync(Url, Entry("USD", 41, key), Ct);
        Assert.Equal("idempotencyKey", (await StockOperationTestData.FieldErrorAsync(response)).Field);
    }

    [Fact]
    public async Task The_same_entry_sent_again_is_written_once_and_another_under_its_key_is_refused()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var before = (await HistoryAsync(admin)).Total;
        var entry = Entry("USD", 42.5m);

        var answers = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => EnteredAsync(admin, entry)));
        await EnteredAsync(admin, Entry("USD", 43));
        var late = await EnteredAsync(admin, entry);
        using var other = await admin.PostAsJsonAsync(Url, entry with { Rate = 44 }, Ct);
        using var otherCurrency = await admin.PostAsJsonAsync(Url, entry with { Currency = "EUR" }, Ct);

        Assert.All(answers, a => Assert.Equal(late, a));
        Assert.Equal((HttpStatusCode.Conflict, HttpStatusCode.Conflict), (other.StatusCode, otherCurrency.StatusCode));
        Assert.Equal(before + 2, (await HistoryAsync(admin)).Total);
        Assert.Equal(43, (await NewestAsync(admin, "USD"))!.Rate);
    }

    [Fact]
    public async Task Of_entries_at_nearly_the_same_time_the_one_written_last_counts_everywhere()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await Task.WhenAll(Enumerable.Range(1, 8).Select(i => EnteredAsync(admin, Entry("EUR", 48 + (i / 100m)))));

        var history = await HistoryAsync(admin, "?take=200");
        var first = history.Items.First(r => r.Currency == "EUR");
        Assert.Equal(first, history.Newest.Single(r => r.Currency == "EUR"));
        Assert.Equal((first.Rate, first.EnteredAt), ((await NewestAsync(admin, "EUR"))!.Rate, (await NewestAsync(admin, "EUR"))!.EnteredAt));

        // The very same moment: the order of writing decides, not the clock.
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO org.GeneralRates (CompanyId, Currency, Rate, EnteredAt, IdempotencyKey)
            SELECT Id, 'EUR', 50, '2027-01-01T00:00:00+00:00', 'an-1' FROM org.Companies;
            INSERT INTO org.GeneralRates (CompanyId, Currency, Rate, EnteredAt, IdempotencyKey)
            SELECT Id, 'EUR', 51, '2027-01-01T00:00:00+00:00', 'an-2' FROM org.Companies;
            """, Ct);
        Assert.Equal(51, (await NewestAsync(admin, "EUR"))!.Rate);
        Assert.Equal([51m, 50m], (await HistoryAsync(admin, "?take=2")).Items.Select(r => r.Rate));
    }

    [Theory]
    [InlineData("UPDATE org.GeneralRates SET Rate = 1")]
    [InlineData("DELETE FROM org.GeneralRates")]
    public async Task An_entry_is_never_changed_or_deleted(string sql)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await EnteredAsync(admin, Entry("USD", 41));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();

        var refused = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(sql, Ct));

        Assert.Contains("Genel kur değiştirilemez", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("skip=-1", "skip")]
    [InlineData("take=0", "take")]
    [InlineData("take=201", "take")]
    public async Task A_page_that_does_not_exist_is_refused_at_its_field(string query, string field)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        using var response = await admin.GetAsync($"{Url}/history?{query}", Ct);
        Assert.Equal(field, (await StockOperationTestData.FieldErrorAsync(response)).Field);
    }
}

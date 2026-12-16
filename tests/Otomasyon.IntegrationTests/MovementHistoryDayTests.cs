namespace Otomasyon.IntegrationTests;

/// <summary>
/// Hareket Geçmişi's day filter (issue 15, K7): a day is an Istanbul day and both ends are included, whatever the
/// server's clock zone (UTC).
/// </summary>
public sealed class MovementHistoryDayTests(ClockApiFactory factory) : IClassFixture<ClockApiFactory>
{
    [Fact]
    public async Task A_day_runs_from_midnight_to_midnight_in_Istanbul_and_both_ends_are_included()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var grease = await world.GreaseAsync();
        var other = await world.GreaseAsync();

        async Task<Guid> AtAsync(string utc, Guid productId)
        {
            factory.Clock.Offset = DateTimeOffset.Parse(utc, System.Globalization.CultureInfo.InvariantCulture) - TimeProvider.System.GetUtcNow();
            return (await world.ReceiveAsync(productId, "AA01", 1)).MovementId;
        }

        var lastOfFirst = await AtAsync("2026-06-01T20:59:59Z", grease.Id);
        var firstOfSecond = await AtAsync("2026-06-01T21:00:00Z", grease.Id);
        var lastOfSecond = await AtAsync("2026-06-02T20:59:59Z", grease.Id);
        var otherOnSecond = await AtAsync("2026-06-02T12:00:00Z", other.Id);
        var firstOfThird = await AtAsync("2026-06-02T21:00:00Z", grease.Id);
        factory.Clock.Offset = TimeSpan.Zero;
        var at = $"?branchId={world.Branch.Id}";

        async Task<IEnumerable<Guid>> IdsAsync(string query) => (await world.Admin.MovementsAsync(at + query)).Items.Select(r => r.Id);

        Assert.Equal([lastOfSecond, otherOnSecond, firstOfSecond], await IdsAsync("&from=2026-06-02&to=2026-06-02"));
        Assert.Equal([lastOfFirst], await IdsAsync("&from=2026-06-01&to=2026-06-01"));
        Assert.Equal([lastOfFirst], await IdsAsync("&to=2026-06-01"));
        Assert.Equal([firstOfThird, lastOfSecond, otherOnSecond, firstOfSecond], await IdsAsync("&from=2026-06-02"));
        Assert.Equal([lastOfSecond, firstOfSecond], await IdsAsync($"&from=2026-06-02&to=2026-06-02&productId={grease.Id}"));
        Assert.Equal([firstOfThird], await IdsAsync("&from=2026-06-03&to=2026-06-03"));
        Assert.Empty(await IdsAsync("&from=2026-06-04"));
    }
}

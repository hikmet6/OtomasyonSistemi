using System.Globalization;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>The day the posting engine books goods on is the Istanbul day: between midnight and 03:00 there, UTC is still on the day before.</summary>
public sealed class StockPostingDayTests(ClockApiFactory factory) : IClassFixture<ClockApiFactory>
{
    [Fact]
    public async Task Goods_without_a_date_get_the_Istanbul_day_and_a_day_ahead_of_it_is_refused()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var (first, second) = (new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 2));

        // 23:50 on the first and 00:10 on the second in Istanbul; the first in UTC both times.
        foreach (var (utc, today) in new[] { ("2026-06-01T20:50:00Z", first), ("2026-06-01T21:10:00Z", second) })
        {
            factory.Clock.Offset = DateTimeOffset.Parse(utc, CultureInfo.InvariantCulture) - TimeProvider.System.GetUtcNow();
            var product = (await world.GreaseAsync()).Id;

            var undated = await world.ReceiveAsync(product, "AA01", 1);
            Assert.Equal(today, (await world.BatchAsync(undated.Lines.Single().BatchId)).ReceiptDate);

            var ahead = await world.PostAsync(new PostingRequest(
                MovementKind.Receipt, [new PostingLine(product, 1, To: new StockTarget(world.Bin("AA01").Id), Batch: world.Bought(today.AddDays(1)))]));
            Assert.Equal((PostingFailureCode.Invalid, "lines[0].receiptDate"), (ahead.Failure!.Code, ahead.Failure.Field));

            await world.ReceiveAsync(product, "AA01", 1, today);
        }

        factory.Clock.Offset = TimeSpan.Zero;
    }
}

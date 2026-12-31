using System.Globalization;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Receiving;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// One price per product and lot (T2-01, K3), every combination: who saves the line, what is sent, whether the price was
/// emptied, what the line had, the lot it goes into and what that lot costs.
/// </summary>
public sealed class ReceiptLotPriceTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static readonly string[] Receiver = [InventoryPermissions.ReceivingView, InventoryPermissions.ReceivingPerform];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // The line before: "new", "-" (no price) or its price. Its lot: "same" or "moved" into the lot. The lot's other line:
    // "none", "-" (no price) or its price. Then the price after, on the line and the lot's other line, or the field refused:
    // for one without the cost permission (whatever is sent), and with it for nothing sent, emptied, 10 sent, 12 sent.
    [Theory]
    [InlineData("new", "same", "none", "-", "-", "-", "10", "12")]
    [InlineData("new", "same", "-", "-", "-", "-", "10", "12")]
    [InlineData("new", "same", "10", "10", "10", "10", "10", "unitPrice")]
    [InlineData("new", "same", "12", "12", "12", "12", "unitPrice", "12")]
    [InlineData("-", "same", "none", "-", "-", "-", "10", "12")]
    [InlineData("-", "same", "-", "-", "-", "-", "10", "12")]
    [InlineData("-", "same", "10", "10", "10", "10", "10", "unitPrice")]
    [InlineData("-", "same", "12", "12", "12", "12", "unitPrice", "12")]
    [InlineData("-", "moved", "none", "-", "-", "-", "10", "12")]
    [InlineData("-", "moved", "-", "-", "-", "-", "10", "12")]
    [InlineData("-", "moved", "10", "10", "10", "10", "10", "unitPrice")]
    [InlineData("-", "moved", "12", "12", "12", "12", "unitPrice", "12")]
    [InlineData("10", "same", "none", "10", "10", "-", "10", "12")]
    [InlineData("10", "same", "-", "10", "10", "-", "10", "12")]
    [InlineData("10", "same", "10", "10", "10", "-", "10", "unitPrice")]
    [InlineData("10", "same", "12", "lotNo", "lotNo", "-", "unitPrice", "12")]
    [InlineData("10", "moved", "none", "10", "10", "-", "10", "12")]
    [InlineData("10", "moved", "-", "10", "10", "-", "10", "12")]
    [InlineData("10", "moved", "10", "10", "10", "10", "10", "unitPrice")]
    [InlineData("10", "moved", "12", "lotNo", "lotNo", "12", "unitPrice", "12")]
    public async Task A_saved_line_leaves_one_price_in_its_lot(
        string own, string move, string lot, string clerks, string nothing, string emptied, string ten, string twelve)
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var clerk = await world.OperatorAsync(Receiver);

        foreach (var clear in new[] { false, true })
        {
            await CheckAsync(clerk, null, clear, clerks);
            await CheckAsync(clerk, 10m, clear, clerks);
            await CheckAsync(clerk, 12m, clear, clerks);
            await CheckAsync(world.Admin, null, clear, clear ? emptied : nothing);
            await CheckAsync(world.Admin, 10m, clear, ten);
            await CheckAsync(world.Admin, 12m, clear, twelve);
        }

        async Task CheckAsync(HttpClient client, decimal? sent, bool clear, string expected)
        {
            var what = $"{(client == clerk ? "clerk" : "admin")}, sent {sent}, clear {clear}";
            var receipt = await world.Admin.OpenedReceiptAsync(ReceiptTestData.Open(world));
            var (lineId, otherId, leftId) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
            var line = ReceiptTestData.Line(bearing.Id, 5, lot: "A");
            var other = line with { ConditionId = world.Open };
            if (lot != "none")
            {
                await SeedAsync(otherId, other, lot);
            }

            if (own != "new")
            {
                await SeedAsync(lineId, line with { LotNo = move == "moved" ? "B" : "A" }, own);
            }

            // A line that stays in the lot the other one leaves: it never changes.
            if (move == "moved")
            {
                await SeedAsync(leftId, other with { LotNo = "B" }, own);
            }

            var before = await PricesAsync(receipt.Id);
            var read = await world.Admin.ReceiptAsync(receipt.Id);

            using var saved = await client.SaveLineAsync(receipt.Id, lineId, line with
            {
                UnitPrice = sent,
                ClearPrice = clear,
                Version = read.Lines.SingleOrDefault(l => l.LineId == lineId)?.Version,
            });

            var after = await PricesAsync(receipt.Id);
            if (expected is "unitPrice" or "lotNo")
            {
                Assert.True(saved.StatusCode == HttpStatusCode.BadRequest, $"{what}: {saved.StatusCode}");
                Assert.Equal((expected, expected == "lotNo" ? ReceiptRules.OnePriceMessage : ReceiptRules.OtherPriceMessage), await StockOperationTestData.FieldErrorAsync(saved));
                Assert.Equal(before, after);
                return;
            }

            Assert.True(saved.StatusCode == HttpStatusCode.OK, $"{what}: {saved.StatusCode}");
            var wanted = new Dictionary<Guid, string>(before) { [lineId] = expected };
            if (lot != "none")
            {
                wanted[otherId] = expected;
            }

            Assert.True(wanted.Count == after.Count && wanted.All(w => after[w.Key] == w.Value),
                $"{what}: wanted {string.Join(", ", wanted.Values)}; was {string.Join(", ", wanted.Keys.Select(k => after.GetValueOrDefault(k)))}");

            // Entered, then priced (or left without a price) in the table: some of these lots only a race could leave behind.
            async Task SeedAsync(Guid id, SaveReceiptLineRequest request, string price)
            {
                await world.Admin.SavedLineAsync(receipt.Id, id, request with { UnitPrice = null });
                decimal? amount = price == "-" ? null : decimal.Parse(price, CultureInfo.InvariantCulture);
                await PriceAsync(id, amount, amount is null ? null : "TRY", null);
            }
        }
    }

    [Fact]
    public async Task Another_rate_is_another_price()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var clerk = await world.OperatorAsync(Receiver);
        var receipt = await world.Admin.OpenedReceiptAsync(ReceiptTestData.Open(world));
        var dollars = ReceiptTestData.Line(bearing.Id, 5, lot: "A", price: 10m) with { Currency = "USD", Rate = 35m };
        var movedId = Guid.NewGuid();
        await world.Admin.SavedLineAsync(receipt.Id, Guid.NewGuid(), dollars);
        var read = await world.Admin.SavedLineAsync(receipt.Id, movedId, dollars with { LotNo = "B", Rate = 36m });

        using var sent = await world.Admin.SaveLineAsync(receipt.Id, Guid.NewGuid(), dollars with { ConditionId = world.Open, Rate = null });
        using var moved = await clerk.SaveLineAsync(receipt.Id, movedId, dollars with { ConditionId = world.Open, Version = read.Lines[1].Version });

        Assert.Equal(("unitPrice", ReceiptRules.OtherPriceMessage), await StockOperationTestData.FieldErrorAsync(sent));
        Assert.Equal(("lotNo", ReceiptRules.OnePriceMessage), await StockOperationTestData.FieldErrorAsync(moved));
    }

    /// <summary>The control's safety net: the first line that differs from an earlier one of its product and lot is named.</summary>
    [Theory]
    [InlineData(12, "USD", 35)]
    [InlineData(10, "EUR", 35)]
    [InlineData(10, "USD", 36)]
    [InlineData(10, "USD", null)]
    [InlineData(null, null, null)]
    public async Task The_control_names_the_first_line_priced_otherwise_than_its_lot(int? price, string? currency, int? rate)
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var (bearing, another) = (await world.BearingAsync(), await world.BearingAsync());
        var line = ReceiptTestData.Line(bearing.Id, 5, 5, 0, lot: "A", price: 10m) with { Currency = "USD", Rate = 35m };
        var receipt = await world.Admin.ReceiptWithAsync(world,
            line, line with { LotNo = "B", UnitPrice = 11m }, line with { ProductId = another.Id, UnitPrice = 13m }, line with { ConditionId = world.Open });
        await PriceAsync(receipt.Lines[3].LineId, price, currency, rate);

        using var refused = await world.Admin.ControlAsync(await world.Admin.ReceiptAsync(receipt.Id));

        Assert.Equal(("lines[3].unitPrice", ReceiptRules.OnePriceMessage), await StockOperationTestData.FieldErrorAsync(refused));
    }

    private async Task PriceAsync(Guid lineId, decimal? price, string? currency, decimal? rate)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().GoodsReceiptLines.Where(l => l.Id == lineId).ExecuteUpdateAsync(
            set => set.SetProperty(l => l.UnitPrice, price).SetProperty(l => l.Currency, currency).SetProperty(l => l.Rate, rate), Ct);
    }

    /// <summary>Each line's price as the table has it: "-" without one, else the amount (every price here is in TRY).</summary>
    private async Task<Dictionary<Guid, string>> PricesAsync(Guid receiptId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var lines = await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().GoodsReceiptLines.AsNoTracking()
            .Where(l => l.ReceiptId == receiptId).ToListAsync(Ct);
        Assert.All(lines, l => Assert.Equal((l.UnitPrice is null ? null : "TRY", null), (l.Currency, l.Rate)));
        return lines.ToDictionary(l => l.Id, l => l.UnitPrice?.ToString("0.##", CultureInfo.InvariantCulture) ?? "-");
    }
}

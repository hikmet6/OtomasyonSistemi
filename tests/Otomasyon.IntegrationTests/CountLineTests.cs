using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Counts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The lines of a count (issue 12): the client names each line, so a line sent again is one line; units, fractions and
/// storage conditions as a stock entry takes them; a passive card may be counted; at most 500 lines; only while counting.
/// </summary>
public sealed class CountLineTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_line_sent_again_is_one_line_another_body_under_its_id_conflicts_and_it_changes_and_goes()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var count = await world.Admin.StartedAsync(world.Bin("AA01").Id);
        var line = CountTestData.Pile(product.Id, 3, world.Boxed);

        await world.Admin.CountedAsync(count.Header.Id, line);
        var again = await world.Admin.CountedAsync(count.Header.Id, line);
        using var other = await world.Admin.AddCountLinesAsync(count.Header.Id, line with { Quantity = 4 });
        using var changed = await world.Admin.PutAsJsonAsync(
            $"/api/counts/{count.Header.Id}/lines/{line.LineId}", new ChangeCountLineRequest(5, null, world.Open), Ct);
        var afterChange = await CountTestData.ReadAsync<CountDetail>(changed);
        var second = await world.Admin.CountedAsync(count.Header.Id, CountTestData.Pile(product.Id, 1, world.Boxed));
        using var deleted = await world.Admin.DeleteAsync($"/api/counts/{count.Header.Id}/lines/{line.LineId}", Ct);
        var afterDelete = await CountTestData.ReadAsync<CountDetail>(deleted);
        using var deletedAgain = await world.Admin.DeleteAsync($"/api/counts/{count.Header.Id}/lines/{line.LineId}", Ct);
        using var changeGone = await world.Admin.PutAsJsonAsync(
            $"/api/counts/{count.Header.Id}/lines/{line.LineId}", new ChangeCountLineRequest(1), Ct);

        var only = Assert.Single(again.Lines);
        Assert.Equal((line.LineId, 3m, world.Boxed, "Kutulu", product.InternalCode), (only.LineId, only.Quantity, only.ConditionId, only.ConditionName, only.InternalCode));
        Assert.Equal((HttpStatusCode.Conflict, CountRules.LineConflictMessage), await CountTestData.RefusedAsync(other));
        Assert.Equal((5m, world.Open), (afterChange.Lines.Single().Quantity, afterChange.Lines.Single().ConditionId));
        Assert.Equal(2, second.Lines.Count);
        Assert.Equal(2, second.Header.LineCount);
        Assert.Equal([1m], afterDelete.Lines.Select(l => l.Quantity));
        Assert.Equal(HttpStatusCode.OK, deletedAgain.StatusCode);
        Assert.Equal((HttpStatusCode.NotFound, CountRules.LineNotFoundMessage), await CountTestData.RefusedAsync(changeGone));
    }

    [Fact]
    public async Task Units_and_fractions_convert_to_base_units_as_a_stock_entry_does()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var box = await world.Admin.CreateUnitAsync(CatalogTestData.NewName("Kutu"));
        var boxed = await world.BearingAsync(units: [new ProductUnit(box.Id, 12)]);
        var grease = await world.GreaseAsync(fractional: true);
        var count = await world.Admin.StartedAsync(world.Bin("AA01").Id);

        var detail = await world.Admin.CountedAsync(count.Header.Id,
            CountTestData.Pile(boxed.Id, 2, world.Boxed, box.Id), CountTestData.Pile(grease.Id, 2.5m));
        using var half = await world.Admin.AddCountLinesAsync(count.Header.Id, CountTestData.Pile(boxed.Id, 2.5m, world.Boxed));
        using var foreign = await world.Admin.AddCountLinesAsync(count.Header.Id, CountTestData.Pile(grease.Id, 1, unitId: box.Id));
        using var zero = await world.Admin.AddCountLinesAsync(count.Header.Id, CountTestData.Pile(grease.Id, 0));
        using var fine = await world.Admin.AddCountLinesAsync(count.Header.Id, CountTestData.Pile(grease.Id, 1.0001m));

        var counted = detail.Lines.Single(l => l.ProductId == boxed.Id);
        Assert.Equal((24m, box.Id, 2m), (counted.Quantity, counted.EnteredUnitId, counted.EnteredQuantity));
        Assert.Equal(2.5m, detail.Lines.Single(l => l.ProductId == grease.Id).Quantity);
        Assert.Equal(("lines[0].quantity", StockQuantityRules.WholeMessage), await StockOperationTestData.FieldErrorAsync(half));
        Assert.Equal("lines[0].unitId", (await StockOperationTestData.FieldErrorAsync(foreign)).Field);
        Assert.Equal("lines[0].quantity", (await StockOperationTestData.FieldErrorAsync(zero)).Field);
        Assert.Equal("lines[0].quantity", (await StockOperationTestData.FieldErrorAsync(fine)).Field);
    }

    [Fact]
    public async Task A_condition_is_chosen_only_on_a_card_that_tracks_it_and_a_passive_card_may_be_counted_a_serial_one_not()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var grease = await world.GreaseAsync();
        var serial = await world.BearingAsync(tracking: TrackingType.Serial);
        var passive = await world.BearingAsync();
        using (var made = await world.Admin.PutAsJsonAsync($"/api/products/{passive.Id}", new SaveProductRequest(
            passive.CategoryId, null, passive.BrandId, passive.Designation, passive.Name, passive.UnitId, IsActive: false, RowVersion: passive.RowVersion), Ct))
        {
            Assert.Equal(HttpStatusCode.OK, made.StatusCode);
        }

        var count = await world.Admin.StartedAsync(world.Bin("AA01").Id);

        var tracked = CountTestData.Pile(bearing.Id, 1, world.Open);
        await world.Admin.CountedAsync(count.Header.Id, tracked, CountTestData.Pile(grease.Id, 1), CountTestData.Pile(passive.Id, 1, world.Boxed));
        using var noCondition = await world.Admin.AddCountLinesAsync(count.Header.Id, CountTestData.Pile(grease.Id, 1), CountTestData.Pile(bearing.Id, 1));
        using var keptOnChange = await world.Admin.PutAsJsonAsync(
            $"/api/counts/{count.Header.Id}/lines/{tracked.LineId}", new ChangeCountLineRequest(4), Ct);
        var detail = await CountTestData.ReadAsync<CountDetail>(keptOnChange);
        using var untracked = await world.Admin.AddCountLinesAsync(count.Header.Id, CountTestData.Pile(grease.Id, 1, world.Boxed));
        using var serialLine = await world.Admin.AddCountLinesAsync(count.Header.Id, CountTestData.Pile(serial.Id, 1));
        using var unknown = await world.Admin.AddCountLinesAsync(count.Header.Id, CountTestData.Pile(Guid.NewGuid(), 1));
        using var badCondition = await world.Admin.AddCountLinesAsync(count.Header.Id, CountTestData.Pile(bearing.Id, 1, Guid.NewGuid()));

        // Review 12, M-1: a tracked card is counted in a named condition, and a change that leaves it out keeps it.
        Assert.Equal(("lines[1].conditionId", CountRules.ConditionRequiredMessage), await StockOperationTestData.FieldErrorAsync(noCondition));
        Assert.Equal((4m, world.Open), (detail.Lines.Single(l => l.ProductId == bearing.Id).Quantity, detail.Lines.Single(l => l.ProductId == bearing.Id).ConditionId));
        Assert.Equal(3, detail.Lines.Count);
        Assert.Equal(world.Unspecified, detail.Lines.Single(l => l.ProductId == grease.Id).ConditionId);
        Assert.Equal(world.Boxed, detail.Lines.Single(l => l.ProductId == passive.Id).ConditionId);
        Assert.Equal("lines[0].conditionId", (await StockOperationTestData.FieldErrorAsync(untracked)).Field);
        Assert.Equal(("lines[0].productId", StockPosting.SerialMessage), await StockOperationTestData.FieldErrorAsync(serialLine));
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal("lines[0].conditionId", (await StockOperationTestData.FieldErrorAsync(badCondition)).Field);
    }

    /// <summary>An area has no rest that could be counted another time: what is not on the list counts as 0 there.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_count_takes_at_most_five_hundred_lines(bool area)
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.GreaseAsync();
        var count = await world.Admin.StartedAsync(area ? world.Incoming() : world.Bin("AA01").Id);
        var message = area ? "Bir sayımda en çok 500 satır olur; aynı ürünün satırlarını birleştirin." : CountRules.LinesFullMessage;
        var full = Enumerable.Range(0, CountLimits.MaxLines).Select(_ => CountTestData.Pile(product.Id, 1)).ToArray();

        using var tooMany = await world.Admin.AddCountLinesAsync(count.Header.Id, [.. full, CountTestData.Pile(product.Id, 1)]);
        var filled = await world.Admin.CountedAsync(count.Header.Id, full);
        using var oneMore = await world.Admin.AddCountLinesAsync(count.Header.Id, CountTestData.Pile(product.Id, 1));
        var resent = await world.Admin.CountedAsync(count.Header.Id, full[0]);

        Assert.Equal(("lines", message), await StockOperationTestData.FieldErrorAsync(tooMany));
        Assert.Equal(CountLimits.MaxLines, filled.Lines.Count);
        Assert.Equal(("lines", message), await StockOperationTestData.FieldErrorAsync(oneMore));
        Assert.Equal(CountLimits.MaxLines, resent.Header.LineCount);
    }

    [Fact]
    public async Task Lines_change_only_while_counting_and_only_where_the_caller_operates()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var count = await world.Admin.StartedAsync(world.Bin("AA01").Id);
        var line = CountTestData.Pile(product.Id, 1, world.Boxed);
        await world.Admin.CountedAsync(count.Header.Id, line);
        var viewer = await world.OperatorAsync(CountTestData.Counter, BranchAccessLevel.View);

        using var looking = await viewer.AddCountLinesAsync(count.Header.Id, CountTestData.Pile(product.Id, 1, world.Boxed));
        await world.SetCountStateAsync(count.Header.Id, CountStatus.PendingApproval);
        using var added = await world.Admin.AddCountLinesAsync(count.Header.Id, CountTestData.Pile(product.Id, 1, world.Boxed));
        using var changed = await world.Admin.PutAsJsonAsync($"/api/counts/{count.Header.Id}/lines/{line.LineId}", new ChangeCountLineRequest(2), Ct);
        using var deleted = await world.Admin.DeleteAsync($"/api/counts/{count.Header.Id}/lines/{line.LineId}", Ct);

        Assert.Equal((HttpStatusCode.Forbidden, CountRules.NoOperateMessage), await CountTestData.RefusedAsync(looking));
        Assert.Equal((HttpStatusCode.Conflict, CountRules.NotCountingMessage), await CountTestData.RefusedAsync(added));
        Assert.Equal((HttpStatusCode.Conflict, CountRules.NotCountingMessage), await CountTestData.RefusedAsync(changed));
        Assert.Equal((HttpStatusCode.Conflict, CountRules.NotCountingMessage), await CountTestData.RefusedAsync(deleted));
        Assert.Equal([1m], (await world.Admin.CountAsync(count.Header.Id)).Lines.Select(l => l.Quantity));
    }

    [Fact]
    public async Task Two_counters_adding_sixteen_lines_at_once_lose_none()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        using var watch = await DeadlockWatch.StartAsync(world);
        var product = await world.BearingAsync();
        var count = await world.Admin.StartedAsync(world.Bin("AA01").Id);
        var counter = await world.OperatorAsync(CountTestData.Counter);

        await StartLine.RunAsync(16, async i =>
        {
            using var response = await (i % 2 == 0 ? world.Admin : counter).AddCountLinesAsync(count.Header.Id, CountTestData.Pile(product.Id, i + 1, world.Boxed));
            return await CountTestData.ReadAsync<CountDetail>(response);
        });

        var detail = await world.Admin.CountAsync(count.Header.Id);
        Assert.Equal(16, detail.Lines.Count);
        Assert.Equal(Enumerable.Range(1, 16).Sum(), detail.Lines.Sum(l => l.Quantity));
        Assert.Empty(watch.Lost);
    }
}

public sealed class CountLineQueryTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    [Fact]
    public async Task A_batch_of_lines_in_other_units_reads_the_cards_units_at_once()
    {
        // Review 12, platform M5: the unit factors of a batch come in one catalog read, not one per card and unit.
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var box = await world.Admin.CreateUnitAsync(CatalogTestData.NewName("Kutu"));
        var cards = new List<ProductSummary>();
        for (var i = 0; i < 12; i++)
        {
            cards.Add(await world.BearingAsync(units: [new ProductUnit(box.Id, 10)]));
        }

        async Task<int> CommandsAsync(string shelf, int lines)
        {
            var count = await world.Admin.StartedAsync(world.Bin(shelf).Id);
            using var counter = new CommandCounter(factory, "CatalogDbContext");
            await world.Admin.CountedAsync(count.Header.Id, [.. cards.Take(lines).Select(c => CountTestData.Pile(c.Id, 1, world.Boxed, box.Id))]);
            return counter.Count;
        }

        Assert.Equal(await CommandsAsync("AA01", 2), await CommandsAsync("AA02", 12));
    }
}

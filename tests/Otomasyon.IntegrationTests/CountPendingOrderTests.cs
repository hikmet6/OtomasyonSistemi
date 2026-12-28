using System.Net.Http.Json;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;
using static Otomasyon.IntegrationTests.CountTestData;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// A shelf with an open count task is suggested last everywhere goods are looked for (T2-05, K7), and never again to the line
/// that marked it (K8); once it is counted the order is the old one.
/// </summary>
public sealed class CountPendingOrderTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    private static async Task<List<(string, decimal)>> SuggestedAsync(StockWorld world, Guid product, decimal quantity) =>
        [.. (await world.Admin.GetFromJsonAsync<List<PickSuggestionInfo>>($"/api/stock/suggest?productId={product}&quantity={quantity}&branchId={world.Branch.Id}", Ct))!
            .Select(s => (s.BinCode, s.Take))];

    private static List<(string, decimal)> Current(PickListLineInfo line) => [.. line.Current.Select(p => (p.BinCode, p.Take))];

    /// <summary>AA01 holds the older goods, so it comes first; a line of another card on it is marked.</summary>
    private async Task<(StockWorld World, Guid Product, PickListDetail Marking)> PendingAsync()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var (product, other) = (await world.BearingAsync(), await world.BearingAsync());
        await world.ReceiveAsync(product.Id, "AA01", 5, Today.AddDays(-30));
        await world.ReceiveAsync(product.Id, "AA02", 5, Today);
        await world.ReceiveAsync(other.Id, "AA01", 5);
        var marking = await world.ListedAsync((other.Id, 1));
        return (world, product.Id, marking);
    }

    [Fact]
    public async Task Opening_a_list_the_suggestion_and_goods_taken_without_a_shelf_leave_it_for_last()
    {
        var (world, product, marking) = await PendingAsync();
        Assert.Equal([("AA01", 5m), ("AA02", 1m)], await SuggestedAsync(world, product, 6));
        await world.Admin.MarkedMissingAsync(marking.Header.Id, marking.Lines[0], world.Bin("AA01").Id);

        Assert.Equal([("AA02", 5m), ("AA01", 1m)], await SuggestedAsync(world, product, 6));
        Assert.Equal([("AA02", 5m), ("AA01", 1m)], (await world.ListedAsync((product, 6))).Lines.OrderByDescending(l => l.Planned).Select(l => (l.SuggestedBinCode!, l.Planned)));
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.PostedAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product, 1, branchId: world.Branch.Id)], PartyId: customer.Id));
        Assert.Equal((5m, 4m), (await world.QuantityAsync(product, "AA01"), await world.QuantityAsync(product, "AA02")));
        await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product, 1)) with { OverrideAllocation = true });
        Assert.Equal((5m, 3m), (await world.QuantityAsync(product, "AA01"), await world.QuantityAsync(product, "AA02")));

        // Nothing else has enough: the shelf is still used.
        await world.PostedAsync(
            new PostingRequest(MovementKind.InternalUse, [StockWorld.Out(product, 4, branchId: world.Branch.Id)], Reason: "Atölye", OverrideAllocation: true),
            world.Actor with { MayOverrideAllocation = true });
        Assert.Equal((4m, 0m), (await world.QuantityAsync(product, "AA01"), await world.QuantityAsync(product, "AA02")));
    }

    [Fact]
    public async Task An_open_list_sends_its_other_lines_elsewhere_and_back_once_the_shelf_is_counted()
    {
        var (world, product, marking) = await PendingAsync();
        var list = await world.ListedAsync((product, 3));
        Assert.Equal(("AA01", 0), (list.Lines[0].SuggestedBinCode, list.Lines[0].Current.Count));

        var marked = await world.Admin.MarkedMissingAsync(marking.Header.Id, marking.Lines[0], world.Bin("AA01").Id);

        var line = (await world.Admin.PickListAsync(list.Header.Id)).Lines[0];
        Assert.Equal([("AA02", 3m)], Current(line));
        Assert.Equal((5m, true, false), (line.OnSuggested, line.SuggestedCountPending, line.SuggestedSetAside));

        // The marking line has no other shelf: it is not sent back, it says "Raf seçin".
        Assert.Empty(marked.Lines[0].Current);
        Assert.Equal((true, true), (marked.Lines[0].SuggestedCountPending, marked.Lines[0].SuggestedSetAside));

        // Counted without a difference: everything is as it was.
        await world.CountedAndApprovedAsync("AA01", Pile(product, 5, list.Lines[0].ConditionId), Pile(marking.Lines[0].ProductId, 5, marking.Lines[0].ConditionId));
        line = (await world.Admin.PickListAsync(list.Header.Id)).Lines[0];
        Assert.Equal((0, false), (line.Current.Count, line.SuggestedCountPending));
        Assert.False((await world.Admin.PickListAsync(marking.Header.Id)).Lines[0].SuggestedSetAside);
        Assert.Equal([("AA01", 5m), ("AA02", 1m)], await SuggestedAsync(world, product, 6));
    }

    [Fact]
    public async Task The_line_that_marked_goes_to_the_other_shelf_and_a_line_with_no_other_place_stays()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var (product, only) = (await world.BearingAsync(), await world.BearingAsync());
        await world.ReceiveAsync(product.Id, "AA01", 5, Today.AddDays(-30));
        await world.ReceiveAsync(product.Id, "AA02", 2, Today);
        await world.ReceiveAsync(only.Id, "AA01", 5);
        var list = await world.ListedAsync((product.Id, 4), (only.Id, 2));
        var line = list.Lines.Single(l => l.ProductId == product.Id);

        var marked = await world.Admin.MarkedMissingAsync(list.Header.Id, line, world.Bin("AA01").Id);

        // Two on AA02 and the rest nowhere: AA01 is not offered to this line, though the system has five there.
        Assert.Equal([("AA02", 2m)], Current(marked.Lines.Single(l => l.Id == line.Id)));
        var other = marked.Lines.Single(l => l.ProductId == only.Id);
        Assert.Equal([("AA01", 2m)], Current(other));
        Assert.Equal((true, false), (other.SuggestedCountPending, other.SuggestedSetAside));

        // The mark withdrawn, the shelf is as good as before.
        var after = await world.Admin.WithdrawnMissAsync(list.Header.Id, marked.Lines.Single(l => l.Id == line.Id).Misses.Single().Id);
        Assert.All(after.Lines, l => Assert.Equal((0, false, false), (l.Current.Count, l.SuggestedCountPending, l.SuggestedSetAside)));
    }

    /// <summary>The line that marked the shelf has fewer places to go, so it is served before one that may still go there (E-1).</summary>
    [Fact]
    public async Task The_line_that_marked_gets_the_other_shelf_before_a_line_that_does_not_need_it()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(product, "AA01", 5, Today.AddDays(-30));
        await world.ReceiveAsync(product, "AA01", 3, Today.AddDays(-20));
        await world.ReceiveAsync(product, "AA02", 3, Today);
        var list = await world.ListedAsync((product, 8));
        Assert.Equal([("AA01", 5m), ("AA01", 3m)], list.Lines.Select(l => (l.SuggestedBinCode!, l.Planned)));

        var marked = await world.Admin.MarkedMissingAsync(list.Header.Id, list.Lines[1], world.Bin("AA01").Id);

        Assert.Equal([("AA02", 3m)], Current(marked.Lines[1]));
        Assert.Equal(["AA01"], Current(marked.Lines[0]).Select(c => c.Item1).Distinct());
        Assert.Equal(5m, Current(marked.Lines[0]).Sum(c => c.Item2));
    }

    /// <summary>Both lines marked a shelf, the later one two: it has the fewest places left, so it chooses first (E-7).</summary>
    [Fact]
    public async Task The_line_that_marked_the_most_shelves_chooses_first()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02", "AA03");
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(product, "AA01", 5, Today.AddDays(-30));
        await world.ReceiveAsync(product, "AA01", 3, Today.AddDays(-20));
        await world.ReceiveAsync(product, "AA02", 5, Today.AddDays(-10));
        await world.ReceiveAsync(product, "AA03", 3, Today);
        var list = await world.ListedAsync((product, 8));
        Assert.Equal([("AA01", 5m), ("AA01", 3m)], list.Lines.Select(l => (l.SuggestedBinCode!, l.Planned)));

        await world.Admin.MarkedMissingAsync(list.Header.Id, list.Lines[0], world.Bin("AA01").Id);
        await world.Admin.MarkedMissingAsync(list.Header.Id, list.Lines[1], world.Bin("AA01").Id);
        var marked = await world.Admin.MarkedMissingAsync(list.Header.Id, list.Lines[1], world.Bin("AA03").Id);

        Assert.Equal([("AA02", 3m)], Current(marked.Lines[1]));
        Assert.Equal([("AA02", 2m), ("AA03", 3m)], Current(marked.Lines[0]).OrderBy(c => c.Item1));
    }

    /// <summary>A place that is not the suggested one can be marked too, and is not named again to that line.</summary>
    [Fact]
    public async Task A_place_named_instead_is_left_out_too_once_the_line_marked_it()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02", "AA03");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 5, Today.AddDays(-30));
        await world.ReceiveAsync(product.Id, "AA02", 5, Today.AddDays(-20));
        await world.ReceiveAsync(product.Id, "AA03", 5, Today);
        var list = await world.ListedAsync((product.Id, 4));
        var first = await world.Admin.MarkedMissingAsync(list.Header.Id, list.Lines[0], world.Bin("AA01").Id);
        Assert.Equal([("AA02", 4m)], Current(first.Lines[0]));

        var second = await world.Admin.MarkedMissingAsync(list.Header.Id, list.Lines[0], world.Bin("AA02").Id);

        Assert.Equal([("AA03", 4m)], Current(second.Lines[0]));
        Assert.Equal(2, second.Lines[0].Misses.Count);

        // Taking from a marked shelf after all is free, and withdraws nothing.
        var picked = await world.Admin.PickedAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, world.Bin("AA01").Id, 4));
        Assert.Equal((false, 2), (picked.List.Header.IsOpen, picked.List.Lines[0].Misses.Count));
    }
}

using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>Goods going out (issue 10, S1): never more than the shelf holds, and an emptied balance stays as a zero row.</summary>
public sealed class StockPostingExitTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    [Fact]
    public async Task What_is_not_on_the_shelf_cannot_go_out()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 3);
        var movements = await world.MovementCountAsync();

        var outcome = await world.PostAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 5, world.Bin("A-01").Id)]));

        Assert.Equal(PostingFailureCode.InsufficientStock, outcome.Failure!.Code);
        Assert.Equal(3m, outcome.Failure.Available);
        Assert.Equal("lines[0].quantity", outcome.Failure.Field);
        Assert.Equal("A-01 rafında 3 var, 5 istendi.", outcome.Failure.Message);
        Assert.Equal(3m, await world.QuantityAsync(product.Id, "A-01"));
        Assert.Equal(movements, await world.MovementCountAsync());
    }

    [Fact]
    public async Task Taking_the_whole_balance_leaves_a_zero_row()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 3);

        await world.PostedAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 3, world.Bin("A-01").Id)]));

        Assert.Equal(0m, Assert.Single(await world.QuantsAsync(product.Id)).Quantity);
        Assert.Equal(2, (await world.LinesAsync(product.Id)).Count);
    }

    [Fact]
    public async Task Two_lines_of_one_posting_cannot_take_the_same_goods_twice()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 3);

        var outcome = await world.PostAsync(new PostingRequest(MovementKind.Sale,
            [StockWorld.Out(product.Id, 2, world.Bin("A-01").Id), StockWorld.Out(product.Id, 2, world.Bin("A-01").Id)]));

        Assert.Equal((PostingFailureCode.InsufficientStock, 1, 1m), (outcome.Failure!.Code, outcome.Failure.LineIndex!.Value, outcome.Failure.Available!.Value));
        Assert.Equal(3m, await world.QuantityAsync(product.Id, "A-01"));
    }

    [Fact]
    public async Task Waste_needs_a_reason_and_records_it()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 3);

        var bare = await world.PostAsync(new PostingRequest(MovementKind.Waste, [StockWorld.Out(product.Id, 1, world.Bin("A-01").Id)]));
        var posted = await world.PostedAsync(new PostingRequest(MovementKind.Waste, [StockWorld.Out(product.Id, 1, world.Bin("A-01").Id)], Reason: "Kırık"));

        Assert.Equal("reason", bare.Failure!.Field);
        Assert.Equal("Kırık", (await world.MovementAsync(posted.MovementId)).Reason);
        Assert.Equal(2m, await world.QuantityAsync(product.Id, "A-01"));
    }

    [Fact]
    public async Task A_sale_price_is_kept_only_with_the_price_permission()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 3);
        PostingRequest Sale() => new(MovementKind.Sale, [StockWorld.Out(product.Id, 1, world.Bin("A-01").Id) with { Price = new LinePrice(40m) }]);

        var priced = await world.PostedAsync(Sale());
        var plain = await world.PostedAsync(Sale(), new PostingActor(world.AdminId));

        var pricedLine = Assert.Single((await world.MovementAsync(priced.MovementId)).Lines);
        Assert.Equal((40m, "TRY"), (pricedLine.UnitPrice!.Value, pricedLine.PriceCurrency));
        Assert.Null(Assert.Single((await world.MovementAsync(plain.MovementId)).Lines).UnitPrice);
    }
}

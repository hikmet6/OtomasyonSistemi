using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Putaway;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>Reading the putaway lists (T2-02): filters, Ayrıntılı Liste, the Raflanacak count (K9), Excel and Raflandı (K7).</summary>
public sealed class PutawayReadTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<(StockWorld World, PutawayDetail Open, PutawayDetail Closed, Guid OpenProduct, Guid ClosedProduct)> TwoListsAsync()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var first = await world.BearingAsync();
        var second = await world.BearingAsync();
        await world.ReceiveIntoIncomingAsync(first.Id, 4, world.Boxed);
        await world.ReceiveIntoIncomingAsync(second.Id, 6, world.Boxed);
        var open = await world.Admin.OpenedAsync(PutawayTestData.Open(world, new PutawayLineRequest(first.Id, world.Boxed, 4)));
        var closed = await world.Admin.OpenedAsync(PutawayTestData.Open(world, new PutawayLineRequest(second.Id, world.Boxed, 6)));
        using var close = await world.Admin.CloseAsync(closed.Header.Id, "Yarın");
        Assert.Equal(HttpStatusCode.OK, close.StatusCode);
        return (world, open, closed, first.Id, second.Id);
    }

    [Fact]
    public async Task The_list_shows_open_lists_by_default_and_filters_by_state_product_and_number()
    {
        var (world, open, closed, _, closedProduct) = await TwoListsAsync();
        var branch = $"branchId={world.Branch.Id}";

        var byDefault = await world.Admin.ListAsync(branch);
        var closedOnly = await world.Admin.ListAsync($"{branch}&state=closed");
        var all = await world.Admin.ListAsync($"{branch}&state=all");
        var byProduct = await world.Admin.ListAsync($"{branch}&state=all&productId={closedProduct}");
        var byNumber = await world.Admin.ListAsync($"{branch}&state=all&q={open.Header.Code[3..].ToLowerInvariant()}");
        using var badState = await world.Admin.GetAsync($"/api/putaway?{branch}&state=yarim", Ct);
        using var badTake = await world.Admin.GetAsync($"/api/putaway?{branch}&take=0", Ct);

        Assert.Equal([open.Header.Id], byDefault.Items.Select(i => i.Id));
        Assert.Equal((1, closed.Header.Id, (PutawayCloseKind?)PutawayCloseKind.ByUser, "Yarın"),
            (closedOnly.Total, closedOnly.Items[0].Id, closedOnly.Items[0].CloseKind, closedOnly.Items[0].CloseReason));
        Assert.Equal([closed.Header.Id, open.Header.Id], all.Items.Select(i => i.Id));
        Assert.Equal([closed.Header.Id], byProduct.Items.Select(i => i.Id));
        Assert.Equal([open.Header.Id], byNumber.Items.Select(i => i.Id));
        Assert.Equal((4m, 0m, 4m, 1), (byDefault.Items[0].Planned, byDefault.Items[0].Shelved, byDefault.Items[0].Remaining, byDefault.Items[0].LineCount));
        Assert.Equal(("state", "take"),
            ((await StockOperationTestData.FieldErrorAsync(badState)).Item1, (await StockOperationTestData.FieldErrorAsync(badTake)).Item1));
    }

    [Fact]
    public async Task The_detailed_list_has_a_row_per_line_with_its_list()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var first = await world.BearingAsync();
        var second = await world.BearingAsync();
        await world.ReceiveAsync(first.Id, "AA01", 1, condition: world.Boxed);
        await world.ReceiveIntoIncomingAsync(first.Id, 4, world.Boxed);
        await world.ReceiveIntoIncomingAsync(second.Id, 6, world.Boxed);
        var list = await world.Admin.OpenedAsync(PutawayTestData.Open(world));
        await world.Admin.ShelvedAsync(list.Header.Id, list.Lines.Single(l => l.ProductId == first.Id).Id, world.Bin("AA01").Id, 3);

        var rows = (await world.Admin.GetFromJsonAsync<PutawayLinePage>($"/api/putaway/lines?branchId={world.Branch.Id}", Ct))!;

        Assert.Equal(2, rows.Total);
        Assert.All(rows.Items, r => Assert.Equal((list.Header.Id, list.Header.Code, true), (r.ListId, r.Code, r.IsOpen)));
        var firstRow = rows.Items.Single(r => r.ProductId == first.Id);
        Assert.Equal((4m, 3m, 1m, "AA01", "Kutulu"), (firstRow.Planned, firstRow.Shelved, firstRow.Remaining, firstRow.SuggestedBinCode, firstRow.ConditionName));
        Assert.Null(rows.Items.Single(r => r.ProductId == second.Id).SuggestedBinCode);
    }

    [Fact]
    public async Task The_count_counts_products_in_Gelenler_with_or_without_a_list_at_the_locations_one_sees()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var other = await StockWorld.CreateAsync(factory, true, "BB01");
        var listed = await world.BearingAsync();
        var unlisted = await world.BearingAsync();
        await world.ReceiveIntoIncomingAsync(listed.Id, 2, world.Boxed);
        await world.ReceiveIntoIncomingAsync(listed.Id, 1, world.Open, new DateOnly(2026, 12, 2));
        await world.ReceiveIntoIncomingAsync(unlisted.Id, 3, world.Boxed);
        await world.Admin.OpenedAsync(PutawayTestData.Open(world, new PutawayLineRequest(listed.Id, world.Boxed, 2)));
        var looker = await world.PutawayUserAsync(BranchAccessLevel.View, PutawayPermissions.View);

        var summary = (await world.Admin.GetFromJsonAsync<PutawaySummary>($"/api/putaway/summary?branchId={world.Branch.Id}", Ct))!;
        var mine = (await looker.GetFromJsonAsync<PutawaySummary>("/api/putaway/summary", Ct))!;
        using var foreign = await looker.GetAsync($"/api/putaway/summary?branchId={other.Branch.Id}", Ct);
        await world.PostedAsync(new PostingRequest(MovementKind.Move,
            [new PostingLine(unlisted.Id, 3, From: new StockSource(BinId: world.Incoming()), To: new StockTarget(world.Bin("AA01").Id))]));
        var after = (await world.Admin.GetFromJsonAsync<PutawaySummary>($"/api/putaway/summary?branchId={world.Branch.Id}", Ct))!;

        Assert.Equal(2, summary.Waiting);
        Assert.Equal(2, mine.Waiting);
        Assert.Equal(HttpStatusCode.Forbidden, foreign.StatusCode);
        Assert.Equal(1, after.Waiting);
    }

    [Fact]
    public async Task Excel_writes_the_screen_s_lists_with_its_filters()
    {
        var (world, open, closed, _, _) = await TwoListsAsync();

        using var lists = await world.Admin.GetAsync($"/api/excel/exports/raflama-listeleri?branchId={world.Branch.Id}&state=all", Ct);
        using var lines = await world.Admin.GetAsync($"/api/excel/exports/raflama-satirlari?branchId={world.Branch.Id}", Ct);
        using var refused = await world.Admin.GetAsync($"/api/excel/exports/raflama-listeleri?state=yarim", Ct);

        var listRows = ExcelTestData.ReadSheet(await lists.Content.ReadAsByteArrayAsync(Ct));
        var lineRows = ExcelTestData.ReadSheet(await lines.Content.ReadAsByteArrayAsync(Ct));
        Assert.Equal(["Liste no", "Lokasyon kodu", "Tarih", "Açan", "Durum", "Kapanış", "Kapanış gerekçesi", "Satır sayısı", "Planlanan", "Raflanan", "Kalan", "Not"],
            listRows[0]);
        Assert.Equal([closed.Header.Code, open.Header.Code], listRows.Skip(1).Select(r => r[0]));
        Assert.Equal(["Kapatıldı", "Açık"], listRows.Skip(1).Select(r => r[4]));
        Assert.Equal([open.Header.Code], lineRows.Skip(1).Select(r => r[0]));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
    }

    [Fact]
    public async Task Raflandi_is_derived_from_Gelenler_and_turns_back_when_a_shelving_is_undone()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        DocumentRef Document() => new(DocumentKind.GoodsReceipt, Guid.NewGuid());
        var nothing = Document();
        var straightToShelf = Document();
        var undone = Document();
        var shelved = Document();
        await world.PostedAsync(new PostingRequest(MovementKind.Receipt,
            [new PostingLine(product.Id, 2, To: new StockTarget(world.Bin("AA01").Id), Batch: new NewBatch(null, null, world.Supplier.Id, straightToShelf))]));
        var wrongReceipt = await world.ReceiveIntoIncomingAsync(product.Id, 2, world.Boxed, source: undone);
        Assert.True((await world.ReverseAsync(wrongReceipt.MovementId, "Yanlış giriş")).Succeeded);
        await world.ReceiveIntoIncomingAsync(product.Id, 5, world.Boxed, source: shelved);

        var waiting = await StatesAsync(world, nothing, straightToShelf, undone, shelved);
        var list = await world.Admin.OpenedAsync(PutawayTestData.Open(world) with { SourceDocument = shelved });
        await world.Admin.ShelvedAsync(list.Header.Id, list.Lines[0].Id, world.Bin("AA01").Id, 3);
        var partly = await StatesAsync(world, shelved);
        // A plain Raf Taşı shelves as well: Raflandı does not look at the lists.
        var move = await world.PostedAsync(new PostingRequest(MovementKind.Move,
            [new PostingLine(product.Id, 2, From: new StockSource(BinId: world.Incoming()), To: new StockTarget(world.Bin("AA01").Id))]));
        var done = await StatesAsync(world, shelved);
        Assert.True((await world.ReverseAsync(move.MovementId, "Yanlış raf")).Succeeded);
        var back = await StatesAsync(world, shelved);

        Assert.Equal(
            [ShelvingState.NothingToShelve, ShelvingState.NothingToShelve, ShelvingState.NothingToShelve, ShelvingState.Waiting],
            [waiting[nothing], waiting[straightToShelf], waiting[undone], waiting[shelved]]);
        Assert.Equal(ShelvingState.Waiting, partly[shelved]);
        Assert.Equal(ShelvingState.Shelved, done[shelved]);
        Assert.Equal(ShelvingState.Waiting, back[shelved]);
    }

    private async Task<IReadOnlyDictionary<DocumentRef, ShelvingState>> StatesAsync(StockWorld world, params DocumentRef[] documents)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<PutawayQueries>().ShelvingStateAsync([.. documents.Select(d => new IncomingScope(world.Branch.Id, d))], Ct);
    }
}

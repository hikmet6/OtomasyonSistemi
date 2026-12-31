using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Inventory.Transfers;

namespace Otomasyon.IntegrationTests;

/// <summary>T2-06, K8, K9, K13b: opening a transfer, reading it, and giving it up while nothing of it has left.</summary>
public sealed class TransferDocumentTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    private Task<TransferRoute> RouteAsync() => TransferRoute.CreateAsync(factory);

    [Fact]
    public async Task Opening_writes_the_document_and_neither_holds_nor_allocates_any_stock()
    {
        var route = await RouteAsync();
        var (first, second) = (await route.Source.BearingAsync(), await route.Source.BearingAsync());
        await route.Source.ReceiveAsync(first.Id, "A-01", 3);
        var movements = await route.Source.MovementCountAsync();

        // More than there is may be asked for; a product named twice adds up on its first line.
        using var opened = await route.Source.Admin.OpenTransferAsync(route.Form(
            new(first.Id, 4), new(second.Id, 2), new(first.Id, 1)) with { Note = " Acele " });

        Assert.Equal(HttpStatusCode.Created, opened.StatusCode);
        var transfer = await PickingTestData.ReadAsync<TransferDetail>(opened);
        Assert.Equal($"/api/transfers/{transfer.Header.Id}", opened.Headers.Location!.ToString());
        Assert.Matches("^TR-[0-9]{6}$", transfer.Header.Code);
        Assert.Equal((TransferStatus.Preparing, "Acele", 2), (transfer.Header.Status, transfer.Header.Note, transfer.Header.LineCount));
        Assert.Equal(
            (route.Source.Branch.Id, route.Source.Branch.Code, route.Target.Branch.Id, route.Target.Branch.Code),
            (transfer.Header.SourceBranchId, transfer.Header.SourceBranchCode, transfer.Header.TargetBranchId, transfer.Header.TargetBranchCode));
        Assert.False(string.IsNullOrEmpty(transfer.Header.CreatedByName));
        Assert.Equal([(first.Id, 5m), (second.Id, 2m)], transfer.Lines.Select(l => (l.ProductId, l.Quantity)));
        Assert.All(transfer.Lines, l => Assert.Equal((0m, 0m, 0m, 0m), (l.InOutgoing!.Value, l.Sent, l.Received, l.OnTheWay)));
        Assert.Equal((first.InternalCode, first.Designation, route.Source.Piece.Name), (transfer.Lines[0].InternalCode, transfer.Lines[0].Designation, transfer.Lines[0].BaseUnitName));
        Assert.Equal(movements, await route.Source.MovementCountAsync());
        Assert.Equal([3m], await route.Source.AssertAllocationsAsync(first.Id));
    }

    [Fact]
    public async Task A_quantity_in_another_unit_is_kept_in_the_base_unit()
    {
        var route = await RouteAsync();
        var box = await route.Source.Admin.CreateUnitAsync(CatalogTestData.NewName("Koli"));
        var product = await route.Source.BearingAsync(units: [new ProductUnit(box.Id, 12)]);

        var transfer = await route.OpenedAsync(new TransferProduct(product.Id, 2, box.Id));

        Assert.Equal(24m, Assert.Single(transfer.Lines).Quantity);
    }

    [Fact]
    public async Task What_is_wrong_in_the_form_is_named_and_costs_no_number()
    {
        var route = await RouteAsync();
        var (product, serial) = (await route.Source.BearingAsync(), await route.Source.BearingAsync(tracking: TrackingType.Serial));
        var good = route.Form(new TransferProduct(product.Id, 1));
        var before = await route.OpenedAsync(new TransferProduct(product.Id, 1));
        async Task<(string, string)> RefusedAsync(OpenTransferRequest form)
        {
            using var response = await route.Source.Admin.OpenTransferAsync(form);
            return await StockOperationTestData.FieldErrorAsync(response);
        }

        Assert.Equal("idempotencyKey", (await RefusedAsync(good with { IdempotencyKey = " " })).Item1);
        Assert.Equal("sourceBranchId", (await RefusedAsync(good with { SourceBranchId = Guid.Empty })).Item1);
        Assert.Equal(("sourceBranchId", "Lokasyon bulunamadı."), await RefusedAsync(good with { SourceBranchId = Guid.NewGuid() }));
        Assert.Equal(("targetBranchId", "Teslim alan lokasyonu seçin."), await RefusedAsync(good with { TargetBranchId = Guid.Empty }));
        Assert.Equal(("targetBranchId", "Lokasyon bulunamadı."), await RefusedAsync(good with { TargetBranchId = Guid.NewGuid() }));
        Assert.Equal(("targetBranchId", TransferService.SameBranchMessage), await RefusedAsync(good with { TargetBranchId = good.SourceBranchId }));
        Assert.Equal("note", (await RefusedAsync(good with { Note = new string('n', TransferLimits.NoteLength + 1) })).Item1);
        Assert.Equal("lines", (await RefusedAsync(good with { Lines = [] })).Item1);
        Assert.Equal("lines", (await RefusedAsync(good with { Lines = [null!] })).Item1);
        Assert.Equal("lines[1].productId", (await RefusedAsync(good with { Lines = [new(product.Id, 1), new(Guid.NewGuid(), 1)] })).Item1);
        Assert.Equal(("lines[0].productId", StockPosting.SerialMessage), await RefusedAsync(good with { Lines = [new(serial.Id, 1)] }));
        Assert.Equal("lines[0].quantity", (await RefusedAsync(good with { Lines = [new(product.Id, 0)] })).Item1);
        Assert.Equal("lines[0].quantity", (await RefusedAsync(good with { Lines = [new(product.Id, 1.5m)] })).Item1);
        Assert.Equal("lines[0].unitId", (await RefusedAsync(good with { Lines = [new(product.Id, 1, Guid.NewGuid())] })).Item1);

        var after = await route.OpenedAsync(new TransferProduct(product.Id, 1));
        Assert.Equal(int.Parse(before.Header.Code[3..], System.Globalization.CultureInfo.InvariantCulture) + 1, int.Parse(after.Header.Code[3..], System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>A line with two faults names one of them: the card before the quantity, the quantity before the unit, the unit before what it makes in base units.</summary>
    [Fact]
    public async Task Of_two_faults_in_a_line_the_first_checked_is_named()
    {
        var route = await RouteAsync();
        var (product, serial) = (await route.Source.BearingAsync(), await route.Source.BearingAsync(tracking: TrackingType.Serial));
        var foreign = Guid.NewGuid();
        async Task<(string, string)> RefusedAsync(params TransferProduct[] lines)
        {
            using var response = await route.Source.Admin.OpenTransferAsync(route.Form(lines));
            return await StockOperationTestData.FieldErrorAsync(response);
        }

        Assert.Equal(("lines[0].productId", "Ürünü seçin."), await RefusedAsync(new TransferProduct(Guid.Empty, 0, foreign)));
        Assert.Equal(("lines[0].productId", "Stok kartı bulunamadı."), await RefusedAsync(new TransferProduct(Guid.NewGuid(), 0, foreign)));
        Assert.Equal(("lines[0].productId", StockPosting.SerialMessage), await RefusedAsync(new TransferProduct(serial.Id, 0, foreign)));
        Assert.Equal(("lines[0].quantity", "Miktar sıfırdan büyük olmalı."), await RefusedAsync(new TransferProduct(product.Id, 0, foreign)));
        Assert.Equal(("lines[0].unitId", "Bu ürün bu birimi kullanmıyor."), await RefusedAsync(new TransferProduct(product.Id, 1.5m, foreign)));
        Assert.Equal(("lines[0].quantity", StockQuantityRules.WholeMessage), await RefusedAsync(new TransferProduct(product.Id, 1.5m, product.UnitId)));
        Assert.Equal(("lines[0].quantity", StockQuantityRules.WholeMessage), await RefusedAsync(new(product.Id, 1.5m), new(Guid.Empty, 1)));
    }

    [Fact]
    public async Task The_same_form_finds_its_transfer_and_another_form_under_its_key_is_refused()
    {
        var route = await RouteAsync();
        var product = await route.Source.BearingAsync();
        var form = route.Form(new TransferProduct(product.Id, 3)) with { IdempotencyKey = Key };

        // Eight at once and one more after them: one transfer, one of them wrote it.
        var answers = await StartLine.RunAsync(8, async _ =>
        {
            using var response = await route.Source.Admin.OpenTransferAsync(form);
            return (response.StatusCode, (await PickingTestData.ReadAsync<TransferDetail>(response)).Header.Id);
        });
        using var again = await route.Source.Admin.OpenTransferAsync(form);

        var id = Assert.Single(answers.Select(a => a.Id).Distinct());
        Assert.Equal(1, answers.Count(a => a.StatusCode == HttpStatusCode.Created));
        Assert.Equal((HttpStatusCode.OK, id), (again.StatusCode, (await PickingTestData.ReadAsync<TransferDetail>(again)).Header.Id));
        foreach (var other in new[]
        {
            form with { Lines = [new(product.Id, 4)] },
            form with { Note = "Başka" },
            form with { SourceBranchId = form.TargetBranchId, TargetBranchId = form.SourceBranchId },
        })
        {
            using var reused = await route.Source.Admin.OpenTransferAsync(other);
            Assert.Equal(HttpStatusCode.Conflict, reused.StatusCode);
            Assert.Equal("idempotencyKey", (await StockOperationTestData.ProblemAsync(reused)).GetProperty("field").GetString());
        }
    }

    [Fact]
    public async Task The_detail_says_what_was_sent_what_came_and_what_is_still_on_the_way()
    {
        var route = await RouteAsync();
        var product = await route.Source.BearingAsync();
        await route.Source.ReceiveAsync(product.Id, "A-01", 10);
        var transfer = await route.OpenedAsync(new TransferProduct(product.Id, 8));
        route = route.For(transfer);
        await route.PickedAsync(product.Id, 7);
        var picked = Assert.Single((await route.ReadAsync()).Lines);
        await route.SentAsync(product.Id, 6);
        await route.ReceivedAsync(product.Id, 4);

        var line = Assert.Single((await route.ReadAsync()).Lines);
        Assert.Equal((8m, 7m, 0m, 0m, 0m), (picked.Quantity, picked.InOutgoing!.Value, picked.Sent, picked.Received, picked.OnTheWay));
        Assert.Equal((8m, 1m, 6m, 4m, 2m), (line.Quantity, line.InOutgoing!.Value, line.Sent, line.Received, line.OnTheWay));
    }

    [Fact]
    public async Task The_list_tells_what_goes_out_from_what_comes_in_and_the_open_ones_from_the_others()
    {
        var route = await RouteAsync();
        var back = route with { Source = route.Target, Target = route.Source };
        var product = await route.Source.BearingAsync();
        var ids = new List<string>();
        foreach (var from in new[] { route, back, route })
        {
            ids.Add((await from.OpenedAsync(new TransferProduct(product.Id, 1))).Header.Code);
        }

        using (var cancelled = await route.Source.Admin.CancelTransferAsync(await IdOfAsync(route, ids[2]), "Vazgeçildi"))
        {
            Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
        }

        var here = $"branchId={route.Source.Branch.Id}";
        async Task<string[]> CodesAsync(string query) => [.. (await route.Source.Admin.TransfersAsync(query)).Items.Select(t => t.Code)];
        Assert.Equal([ids[1], ids[0]], await CodesAsync(here));
        Assert.Equal([ids[0]], await CodesAsync(here + "&direction=out"));
        Assert.Equal([ids[1]], await CodesAsync(here + "&direction=in"));
        Assert.Equal([ids[2]], await CodesAsync(here + "&state=closed"));
        Assert.Equal([ids[1], ids[0]], await CodesAsync(here + "&state=preparing"));
        Assert.Empty(await CodesAsync(here + "&state=ontheway"));
        Assert.Equal([ids[2], ids[1], ids[0]], await CodesAsync(here + "&state=all"));
        Assert.Equal([ids[1]], await CodesAsync($"q={ids[1].ToLowerInvariant()}"));
        var page = await route.Source.Admin.TransfersAsync(here + "&state=all&skip=1&take=1");
        Assert.Equal((3, ids[1]), (page.Total, Assert.Single(page.Items).Code));
        foreach (var (query, field) in new[] { ("state=yok", "state"), ("direction=yok", "direction"), ("skip=-1", "skip"), ("take=0", "take"), ("take=201", "take") })
        {
            using var wrong = await route.Source.Admin.GetAsync("/api/transfers?" + query, Ct);
            Assert.Equal(field, (await StockOperationTestData.FieldErrorAsync(wrong)).Field);
        }
    }

    [Fact]
    public async Task A_transfer_nothing_was_picked_for_is_cancelled_with_a_reason_once()
    {
        var route = await RouteAsync();
        var product = await route.Source.BearingAsync();
        var id = (await route.OpenedAsync(new TransferProduct(product.Id, 1))).Header.Id;

        using var noReason = await route.Source.Admin.CancelTransferAsync(id, " ");
        using var longReason = await route.Source.Admin.CancelTransferAsync(id, new string('g', TransferLimits.ReasonLength + 1));
        using var unknown = await route.Source.Admin.CancelTransferAsync(Guid.NewGuid(), "Yok");
        using var cancelled = await route.Source.Admin.CancelTransferAsync(id, " Yanlış lokasyon ");
        using var again = await route.Source.Admin.CancelTransferAsync(id, "Yanlış lokasyon");
        using var other = await route.Source.Admin.CancelTransferAsync(id, "Başka gerekçe");

        Assert.Equal("reason", (await StockOperationTestData.FieldErrorAsync(noReason)).Field);
        Assert.Equal("reason", (await StockOperationTestData.FieldErrorAsync(longReason)).Field);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        var transfer = await PickingTestData.ReadAsync<TransferDetail>(cancelled);
        Assert.Equal((TransferStatus.Cancelled, "Yanlış lokasyon"), (transfer.Header.Status, transfer.CancelReason));
        Assert.NotNull(transfer.CancelledAt);
        Assert.False(string.IsNullOrEmpty(transfer.CancelledByName));
        // The same click twice is one cancelling.
        Assert.Equal(transfer.CancelledAt, (await PickingTestData.ReadAsync<TransferDetail>(again)).CancelledAt);
        Assert.Equal((HttpStatusCode.Conflict, TransferService.CancelledMessage), (other.StatusCode, await TitleAsync(other)));
    }

    [Fact]
    public async Task Goods_that_were_picked_go_back_to_a_shelf_first_and_what_left_is_not_cancelled()
    {
        var route = await RouteAsync();
        var product = await route.Source.BearingAsync();
        await route.Source.ReceiveAsync(product.Id, "A-01", 2);
        route = route.For(await route.OpenedAsync(new TransferProduct(product.Id, 2)));
        await route.PickedAsync(product.Id, 2);

        using var held = await route.Source.Admin.CancelTransferAsync(route.Document.Id, "Vazgeçildi");
        Assert.Equal((HttpStatusCode.Conflict, TransferService.ReturnFirstMessage), (held.StatusCode, await TitleAsync(held)));
        Assert.Equal((TransferStatus.Preparing, null), ((await route.ReadAsync()).Header.Status, (await route.ReadAsync()).CancelReason));

        // The vehicle's step comes with step 4: the state is written by hand here.
        await route.Source.InventoryAsync(db => db.Set<Transfer>().Where(t => t.Id == route.Document.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.Status, TransferStatus.OnTheWay), Ct));
        using var left = await route.Source.Admin.CancelTransferAsync(route.Document.Id, "Vazgeçildi");
        Assert.Equal((HttpStatusCode.Conflict, TransferService.LeftMessage), (left.StatusCode, await TitleAsync(left)));
    }

    /// <summary>What an open transfer asks for is in the card's base unit: neither goes away under it (as for an order, T2-03 K20).</summary>
    [Fact]
    public async Task A_card_an_open_transfer_asks_for_is_in_use()
    {
        var route = await RouteAsync();
        var (asked, dropped, fraction) = (await route.Source.BearingAsync(), await route.Source.BearingAsync(), await route.Source.GreaseAsync(fractional: true));
        await route.OpenedAsync(new TransferProduct(asked.Id, 1), new TransferProduct(fraction.Id, 1.5m));
        var cancelled = await route.OpenedAsync(new TransferProduct(dropped.Id, 1));
        using (await route.Source.Admin.CancelTransferAsync(cancelled.Header.Id, "Vazgeçildi"))
        {
        }

        async Task<bool> UsedAsync(Guid product) => await route.Source.InventoryAsync(db => new StockUsage(db).HasStockOrMovementsAsync(product, Ct));
        Assert.Equal((true, false), (await UsedAsync(asked.Id), await UsedAsync(dropped.Id)));
        Assert.True(await route.Source.InventoryAsync(db => new StockUsage(db).AnyHasFractionalQuantityAsync([fraction.Id], Ct)));
        Assert.False(await route.Source.InventoryAsync(db => new StockUsage(db).AnyHasFractionalQuantityAsync([asked.Id], Ct)));
    }

    private static async Task<string> TitleAsync(HttpResponseMessage response) => (await StockOperationTestData.ProblemAsync(response)).GetProperty("title").GetString()!;

    private static async Task<Guid> IdOfAsync(TransferRoute route, string code) =>
        Assert.Single((await route.Source.Admin.TransfersAsync("state=all&q=" + code)).Items).Id;
}

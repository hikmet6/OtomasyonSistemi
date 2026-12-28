using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// T2-06, K19: "Depoya gönder" opens a transfer and takes its goods from Gelenler to Gidecekler in one transaction, without a
/// pick list; what is refused or repeated opens nothing and uses up no number.
/// </summary>
public sealed class TransferIncomingTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const int Rounds = 12;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    private static SendIncomingRequest Form(TransferRoute route, params TransferIncomingLine[] lines) => new(Key, route.Source.Branch.Id, route.Target.Branch.Id, lines);

    private static async Task<TransferOperationResult> WrittenAsync(TransferRoute route, SendIncomingRequest form)
    {
        using var response = await route.Source.Admin.SendIncomingAsync(form);
        return await PickingTestData.ReadAsync<TransferOperationResult>(response);
    }

    private static async Task<(HttpStatusCode Status, string? Title)> RefusedAsync(Task<HttpResponseMessage> call)
    {
        using var response = await call;
        var text = await response.Content.ReadAsStringAsync(Ct);
        if (text.Length == 0)
        {
            return (response.StatusCode, null);
        }

        var problem = JsonDocument.Parse(text).RootElement;
        return (response.StatusCode, problem.TryGetProperty("errors", out var errors)
            ? errors.EnumerateObject().First().Value[0].GetString()
            : problem.GetProperty("title").GetString());
    }

    private static int Number(string code) => int.Parse(code[3..], CultureInfo.InvariantCulture);

    private static Task<int> OpenedAsync(TransferRoute route) =>
        route.Source.InventoryAsync(db => db.Transfers.CountAsync(t => t.SourceBranchId == route.Source.Branch.Id, Ct));

    [Fact]
    public async Task Goods_in_Gelenler_go_to_Gidecekler_under_a_new_transfer_without_a_pick_list()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var box = await route.Source.Admin.CreateUnitAsync(CatalogTestData.NewName("Koli"));
        var (bearing, other) = ((await route.Source.BearingAsync(units: [new Otomasyon.Modules.Catalog.Contracts.ProductUnit(box.Id, 6)])).Id, (await route.Source.BearingAsync()).Id);
        await route.Source.ReceiveAsync(bearing, BinAreas.IncomingCode, 14);
        await route.Source.ReceiveAsync(bearing, "A-01", 3);
        await route.Source.ReceiveAsync(other, BinAreas.IncomingCode, 2);

        var sent = await WrittenAsync(route, Form(route, new(bearing, 2, box.Id), new(other, 1), new(bearing, 1)) with { Note = " Depoya ait " });

        // A product named twice is one line of the transfer.
        Assert.Equal((TransferStatus.Preparing, "Depoya ait", null), (sent.Transfer.Header.Status, sent.Transfer.Header.Note, sent.Transfer.OpenPickList));
        Assert.Equal([(bearing, 13m, 13m), (other, 1m, 1m)], sent.Transfer.Lines.Select(l => (l.ProductId, l.Quantity, l.InOutgoing!.Value)));
        Assert.Equal((1m, 3m, 1m),
            (await route.Source.QuantityAsync(bearing, BinAreas.IncomingCode), await route.Source.QuantityAsync(bearing, "A-01"), await route.Source.QuantityAsync(other, BinAreas.IncomingCode)));
        var movement = await route.Source.MovementAsync(sent.Operation.MovementId);
        Assert.Equal((MovementKind.Pick, DocumentKind.Transfer, sent.Transfer.Header.Id), (movement.Kind, movement.DocumentKind, movement.DocumentId));

        // The rest of its way is any transfer's.
        await route.Source.Admin.DispatchedAsync(sent.Transfer.Header.Id);
        Assert.Equal(TransferStatus.Received, (await route.Source.Admin.TakenOverAsync(sent.Transfer.Header.Id)).Transfer.Header.Status);
        Assert.Equal(13m, await route.AtTargetAsync(bearing));
        await route.Source.AssertLedgerMatchesBalancesAsync(bearing);
    }

    [Fact]
    public async Task What_is_refused_opens_no_transfer_and_uses_up_no_number()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var (admin, product) = (route.Source.Admin, (await route.Source.BearingAsync()).Id);
        await route.Source.ReceiveAsync(product, BinAreas.IncomingCode, 5);
        await route.Source.ReceiveAsync(product, "A-01", 5);
        var before = Number((await route.OpenedAsync(new TransferProduct(product, 1))).Header.Code);
        var ok = new TransferIncomingLine(product, 1);

        // More than Gelenler has, though a shelf has it: only what arrived goes on this way.
        Assert.Equal(HttpStatusCode.Conflict, (await RefusedAsync(admin.SendIncomingAsync(Form(route, new TransferIncomingLine(product, 6))))).Status);
        foreach (var form in new[]
        {
            Form(route), Form(route, new TransferIncomingLine(product, 0)), Form(route, new TransferIncomingLine(Guid.NewGuid(), 1)), Form(route, ok) with { IdempotencyKey = " " },
            Form(route, ok) with { TargetBranchId = route.Source.Branch.Id }, Form(route, ok) with { TargetBranchId = Guid.Empty }, Form(route, ok) with { SourceBranchId = Guid.NewGuid() },
            Form(route, ok) with { Note = new string('x', 501) }, Form(route, ok, new TransferIncomingLine(product, 1, Guid.NewGuid())),
        })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await RefusedAsync(admin.SendIncomingAsync(form))).Status);
        }

        Assert.Equal((1, 5m), (await OpenedAsync(route), await route.Source.QuantityAsync(product, BinAreas.IncomingCode)));
        Assert.Equal(before + 1, Number((await WrittenAsync(route, Form(route, ok))).Transfer.Header.Code));
    }

    /// <summary>
    /// S-6: from one receipt's list only the goods that receipt brought go on, though an older batch lies in Gelenler too; the
    /// same form is answered again, and its key does not fit another receipt.
    /// </summary>
    [Fact]
    public async Task Goods_of_one_receipt_go_on_without_touching_anothers()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var (world, admin) = (route.Source, route.Source.Admin);
        var product = (await world.BearingAsync()).Id;
        var (mine, other) = (new DocumentRef(DocumentKind.GoodsReceipt, Guid.NewGuid()), new DocumentRef(DocumentKind.GoodsReceipt, Guid.NewGuid()));
        await world.ReceiveIntoIncomingAsync(product, 5, world.Boxed, new DateOnly(2026, 11, 1), other);
        await world.ReceiveIntoIncomingAsync(product, 9, world.Boxed, new DateOnly(2026, 11, 2));
        await world.ReceiveIntoIncomingAsync(product, 2, world.Boxed, new DateOnly(2026, 12, 1), mine);
        await world.ReceiveIntoIncomingAsync(product, 2, world.Boxed, new DateOnly(2026, 12, 2), mine);
        var form = Form(route, new TransferIncomingLine(product, 4, ConditionId: world.Boxed)) with { SourceDocument = mine };

        Assert.Equal((HttpStatusCode.Conflict, "Kaynak belgenin malından 4 var, 5 istendi."),
            await RefusedAsync(admin.SendIncomingAsync(form with { Lines = [new(product, 5, ConditionId: world.Boxed)] })));
        foreach (var wrong in new[] { new DocumentRef(DocumentKind.GoodsReceipt, Guid.Empty), new DocumentRef(DocumentKind.None, Guid.NewGuid()), new DocumentRef(DocumentKind.PutawayList, Guid.NewGuid()) })
        {
            Assert.Equal((HttpStatusCode.BadRequest, "Kaynak belge geçersiz."), await RefusedAsync(admin.SendIncomingAsync(form with { SourceDocument = wrong })));
        }

        var sent = await WrittenAsync(route, form);
        var batches = new List<DocumentRef>();
        foreach (var line in sent.Operation.Lines)
        {
            var batch = await world.BatchAsync(line.BatchId);
            batches.Add(new DocumentRef(batch.SourceDocumentKind, batch.SourceDocumentId));
        }

        Assert.Equal([mine, mine], batches);
        Assert.Equal(14m, await world.QuantityAsync(product, BinAreas.IncomingCode));
        var again = await WrittenAsync(route, form);
        Assert.Equal((sent.Operation.MovementId, true), (again.Operation.MovementId, again.Operation.AlreadyPosted));
        foreach (var changed in new DocumentRef?[] { other, null })
        {
            Assert.Equal((HttpStatusCode.Conflict, StockPosting.KeyReusedMessage), await RefusedAsync(admin.SendIncomingAsync(form with { SourceDocument = changed })));
        }

        await world.AssertLedgerMatchesBalancesAsync(product);
    }

    /// <summary>F-8: goods allocated to orders stay unless one who may goes past them; then the order gives way and nothing else is needed.</summary>
    [Fact]
    public async Task Allocated_goods_go_on_only_past_the_orders_and_with_the_permission()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(product, BinAreas.IncomingCode, 5);
        var order = await route.Source.WriteOrderAsync(product, 4, 4);
        var form = Form(route, new TransferIncomingLine(product, 3));
        using var plain = await route.Source.OperatorAsync([TransferPermissions.View, TransferPermissions.Create]);
        using var allowed = await route.Source.OperatorAsync([TransferPermissions.View, TransferPermissions.Create, InventoryPermissions.AllocationOverride]);

        using (var refused = await allowed.SendIncomingAsync(form))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Contains((await route.Source.OrderRowAsync(order)).Code, await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        Assert.Equal((HttpStatusCode.Forbidden, StockPosting.OverrideMessage), await RefusedAsync(plain.SendIncomingAsync(form with { OverrideAllocation = true })));
        Assert.Equal((0, 4m), (await OpenedAsync(route), await route.Source.AllocatedAsync(order, product)));

        using var sent = await allowed.SendIncomingAsync(form with { OverrideAllocation = true });
        var transfer = (await PickingTestData.ReadAsync<TransferOperationResult>(sent)).Transfer;
        Assert.Equal((3m, 2m), (transfer.Lines[0].InOutgoing, await route.Source.AllocatedAsync(order, product)));
        Assert.Equal([0m], await route.Source.AssertAllocationsAsync(product));
    }

    [Fact]
    public async Task Only_who_works_at_the_sending_location_and_opens_transfers_sends_goods_on()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(product, BinAreas.IncomingCode, 5);
        var form = Form(route, new TransferIncomingLine(product, 1));
        using var elsewhere = await route.Target.OperatorAsync([TransferPermissions.View, TransferPermissions.Create]);
        using var watching = await route.Source.OperatorAsync([TransferPermissions.View, TransferPermissions.Create], BranchAccessLevel.View);
        using var shelving = await route.Source.OperatorAsync([TransferPermissions.View, PutawayPermissions.Perform, PickListPermissions.Execute]);

        foreach (var client in new[] { elsewhere, watching, shelving })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await RefusedAsync(client.SendIncomingAsync(form))).Status);
        }

        Assert.Equal(0, await OpenedAsync(route));
        using var warehouse = await route.Source.OperatorAsync([TransferPermissions.View, TransferPermissions.Create]);
        using var sent = await warehouse.SendIncomingAsync(form);
        Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
    }

    /// <summary>K8: one form is one transfer, however often and however quickly it is sent; another form under its key is refused.</summary>
    [Fact]
    public async Task One_form_sent_twice_opens_one_transfer()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var admin = route.Source.Admin;
        for (var round = 0; round < Rounds; round++)
        {
            var product = (await route.Source.BearingAsync()).Id;
            await route.Source.ReceiveAsync(product, BinAreas.IncomingCode, 5);
            var form = Form(route, new TransferIncomingLine(product, 3));

            var responses = await StartLine.RunAsync(2, async i =>
            {
                await Task.Delay(i * round, Ct);
                return await admin.SendIncomingAsync(form);
            });
            var results = new List<TransferOperationResult>();
            foreach (var response in responses)
            {
                results.Add(await PickingTestData.ReadAsync<TransferOperationResult>(response));
                response.Dispose();
            }

            Assert.Equal((results[0].Transfer.Header.Code, results[0].Operation.MovementId), (results[1].Transfer.Header.Code, results[1].Operation.MovementId));
            Assert.Equal((round + 1, 2m), (await OpenedAsync(route), await route.Source.QuantityAsync(product, BinAreas.IncomingCode)));
            foreach (var other in new[]
            {
                form with { TargetBranchId = route.Source.Branch.Id }, form with { Note = "Başka" }, form with { Lines = [new(product, 1)] },
                form with { SourceBranchId = Guid.Empty }, form with { SourceBranchId = Guid.NewGuid() }, form with { SourceBranchId = route.Target.Branch.Id },
            })
            {
                Assert.Equal((HttpStatusCode.Conflict, StockPosting.KeyReusedMessage), await RefusedAsync(admin.SendIncomingAsync(other)));
            }
        }

        // An ordinary transfer's key opened no goods: it is not taken for this form's.
        var plain = route.Form(new TransferProduct((await route.Source.BearingAsync()).Id, 1));
        using (var opened = await admin.OpenTransferAsync(plain))
        {
            Assert.Equal(HttpStatusCode.Created, opened.StatusCode);
        }

        var product2 = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(product2, BinAreas.IncomingCode, 1);
        Assert.Equal((HttpStatusCode.Conflict, StockPosting.KeyReusedMessage),
            await RefusedAsync(admin.SendIncomingAsync(Form(route, new TransferIncomingLine(product2, 1)) with { IdempotencyKey = plain.IdempotencyKey })));
        Assert.Equal(1m, await route.Source.QuantityAsync(product2, BinAreas.IncomingCode));
    }

    /// <summary>The same goods sent on by two, or sent on while an order takes them: they go once, and a refused one leaves no gap in the numbers.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_same_goods_go_on_once(bool ordered)
    {
        var route = await TransferRoute.CreateAsync(factory);
        var codes = new List<int>();
        for (var round = 0; round < Rounds; round++)
        {
            var product = (await route.Source.BearingAsync()).Id;
            await route.Source.ReceiveAsync(product, BinAreas.IncomingCode, 5);

            var sent = await StartLine.RunAsync(2, async i =>
            {
                await Task.Delay((round % 2 == i ? 1 : 0) * round, Ct);
                if (i == 0 && ordered)
                {
                    await route.Source.OrderedAsync((product, 5));
                    return null;
                }

                using var response = await route.Source.Admin.SendIncomingAsync(Form(route, new TransferIncomingLine(product, 5)));
                Assert.True(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict, response.StatusCode.ToString());
                return response.IsSuccessStatusCode ? await PickingTestData.ReadAsync<TransferOperationResult>(response) : null;
            });

            var went = sent.OfType<TransferOperationResult>().ToList();
            if (!ordered)
            {
                Assert.Single(went);
            }

            codes.AddRange(went.Select(w => Number(w.Transfer.Header.Code)));
            Assert.Equal(5m - (5m * went.Count), await route.Source.QuantityAsync(product, BinAreas.IncomingCode));
            await route.Source.AssertAllocationsAsync(product);
            await route.Source.AssertLedgerMatchesBalancesAsync(product);
        }

        Assert.Equal((codes.Count, codes.Count), (await OpenedAsync(route), codes.Count == 0 ? 0 : codes.Max() - codes.Min() + 1));
    }
}

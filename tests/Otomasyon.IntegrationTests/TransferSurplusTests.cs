using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Inventory.Transfers;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// T2-06, K18 (owner answer S30): the receiver reports goods nobody sent, which moves nothing; the sender adds them to the
/// transfer, once, with a slip of their own, or rejects the report with a reason the receiver reads.
/// </summary>
public sealed class TransferSurplusTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static readonly string[] Resolver = [TransferPermissions.View, TransferPermissions.Resolve];

    private static readonly string[] Receiver = [TransferPermissions.View, TransferPermissions.Receive];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    /// <summary>Four of a product sent and taken over; five more of it on the sender's A-01.</summary>
    private async Task<(TransferRoute Route, Guid Product)> ReceivedAsync()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.BearingAsync()).Id;
        route = route.For(await route.OpenedAsync(new TransferProduct(product, 4)));
        await route.PickedAsync(product, 4, receive: true);
        await route.Source.Admin.DispatchedAsync(route.Document.Id);
        await route.Source.Admin.TakenOverAsync(route.Document.Id);
        await route.Source.ReceiveAsync(product, "A-01", 5);
        return (route, product);
    }

    private static async Task<TransferSurplusInfo> ReportedAsync(TransferRoute route, Guid product, decimal quantity, string? note = null)
    {
        using var response = await route.Source.Admin.ReportSurplusAsync(route.Document.Id, new ReportSurplusRequest(Key, product, quantity, Note: note));
        return (await PickingTestData.ReadAsync<TransferDetail>(response)).Surpluses[0];
    }

    private static async Task<T> WrittenAsync<T>(Task<HttpResponseMessage> call)
    {
        using var response = await call;
        return await PickingTestData.ReadAsync<T>(response);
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

    [Fact]
    public async Task A_report_moves_nothing_until_the_sender_adds_the_goods_with_a_slip_of_their_own()
    {
        var (route, product) = await ReceivedAsync();
        var (admin, id) = (route.Source.Admin, route.Document.Id);
        var first = Assert.Single((await route.ReadAsync()).Slips).Code;

        var report = await ReportedAsync(route, product, 2, " Kutuda fazlaydı ");
        Assert.Equal((TransferSurplusState.Open, 2m, "Kutuda fazlaydı"), (report.State, report.Quantity, report.Note));
        Assert.Equal((TransferStatus.Received, 4m, 5m, 0m),
            ((await route.ReadAsync()).Header.Status, await route.AtTargetAsync(product), await route.Source.QuantityAsync(product, "A-01"), await route.AtSourceAsync(product, BinKind.InTransit)));

        var added = await WrittenAsync<TransferOperationResult>(admin.AddSurplusAsync(id, report.Id, new AddSurplusRequest(Key, route.Source.Bin("A-01").Id)));
        var line = Assert.Single(added.Transfer.Lines);
        Assert.Equal((TransferStatus.OnTheWay, null, 6m, 2m, 2m), (added.Transfer.Header.Status, added.Transfer.Header.ReceivedAt, line.Sent, line.Added, line.OnTheWay));
        Assert.Equal((3m, 2m), (await route.Source.QuantityAsync(product, "A-01"), await route.AtSourceAsync(product, BinKind.InTransit)));
        Assert.Equal(MovementKind.TransferDispatch, (await route.Source.MovementAsync(added.Operation.MovementId)).Kind);

        // S31: a number of its own, the next of the series, on the slip, the report and in Hareketler.
        Assert.NotEqual(first, added.Slip!.Code);
        Assert.Equal((TransferSurplusState.Added, added.Slip.Code, null), (added.Transfer.Surpluses[0].State, added.Transfer.Surpluses[0].SlipCode, added.Transfer.Surpluses[0].Reason));
        Assert.Equal([added.Slip.Code, first], added.Transfer.Slips.Select(s => s.Code));
        Assert.Equal((MovementKind.TransferDispatch, added.Slip.Code, "A-01"), (added.Transfer.Steps[0].Kind, added.Transfer.Steps[0].SlipCode, added.Transfer.Steps[0].Lines[0].Place));

        // The receiver takes them over like the rest.
        var came = await admin.TakenOverAsync(id);
        Assert.Equal((TransferStatus.Received, 6m), (came.Transfer.Header.Status, await route.AtTargetAsync(product)));
        await route.Source.AssertLedgerMatchesBalancesAsync(product);
    }

    /// <summary>"Farklı mal": a product nobody asked for joins the transfer with nothing asked for; without a shelf the smart pick chooses.</summary>
    [Fact]
    public async Task Something_else_than_was_sent_is_reported_and_added_too()
    {
        var (route, _) = await ReceivedAsync();
        var (admin, id) = (route.Source.Admin, route.Document.Id);
        var box = await admin.CreateUnitAsync(CatalogTestData.NewName("Koli"));
        var other = await route.Source.BearingAsync(units: [new Otomasyon.Modules.Catalog.Contracts.ProductUnit(box.Id, 12)]);
        await route.Source.ReceiveAsync(other.Id, "A-02", 3);

        using var response = await admin.ReportSurplusAsync(id, new ReportSurplusRequest(Key, other.Id, 1, box.Id));
        var reported = await PickingTestData.ReadAsync<TransferDetail>(response);
        Assert.Equal((other.InternalCode, 12m), (reported.Surpluses[0].InternalCode, reported.Surpluses[0].Quantity));
        Assert.Single(reported.Lines);
        await WrittenAsync<TransferDetail>(admin.RejectSurplusAsync(id, reported.Surpluses[0].Id, "Bizim değil"));

        var report = await ReportedAsync(route, other.Id, 3);
        var added = await WrittenAsync<TransferOperationResult>(admin.AddSurplusAsync(id, report.Id, new AddSurplusRequest(Key)));
        var line = added.Transfer.Lines.Single(l => l.ProductId == other.Id);
        Assert.Equal((0m, 3m, 3m), (line.Quantity, line.Sent, line.OnTheWay));
        Assert.Equal(TransferStatus.Received, (await admin.TakenOverAsync(id)).Transfer.Header.Status);
        Assert.Equal(3m, await route.AtTargetAsync(other.Id));
    }

    [Fact]
    public async Task A_rejection_says_why_and_moves_nothing()
    {
        var (route, product) = await ReceivedAsync();
        var (admin, id) = (route.Source.Admin, route.Document.Id);
        var report = await ReportedAsync(route, product, 2);

        foreach (var empty in new[] { null, "  " })
        {
            Assert.Equal((HttpStatusCode.BadRequest, "Ret gerekçesini yazın."), await RefusedAsync(admin.RejectSurplusAsync(id, report.Id, empty)));
        }

        var rejected = await WrittenAsync<TransferDetail>(admin.RejectSurplusAsync(id, report.Id, " Bizden çıkmadı "));
        Assert.Equal((TransferSurplusState.Rejected, "Bizden çıkmadı", TransferStatus.Received),
            (rejected.Surpluses[0].State, rejected.Surpluses[0].Reason, rejected.Header.Status));
        Assert.False(string.IsNullOrEmpty(rejected.Surpluses[0].ResolvedByName));

        // Sent again it is answered; another reason, or adding it after all, is too late.
        await WrittenAsync<TransferDetail>(admin.RejectSurplusAsync(id, report.Id, "Bizden çıkmadı"));
        Assert.Equal((HttpStatusCode.Conflict, TransferService.SurplusResolvedMessage), await RefusedAsync(admin.RejectSurplusAsync(id, report.Id, "Başka")));
        Assert.Equal((HttpStatusCode.Conflict, TransferService.SurplusResolvedMessage), await RefusedAsync(admin.AddSurplusAsync(id, report.Id, new AddSurplusRequest(Key))));
        Assert.Equal((5m, 4m), (await route.Source.QuantityAsync(product, "A-01"), await route.AtTargetAsync(product)));
    }

    [Fact]
    public async Task A_report_names_a_product_a_quantity_and_a_transfer_that_left()
    {
        var (route, product) = await ReceivedAsync();
        var (admin, id) = (route.Source.Admin, route.Document.Id);
        var waiting = await route.OpenedAsync(new TransferProduct(product, 1));

        Assert.Equal((HttpStatusCode.Conflict, TransferService.NothingSentMessage), await RefusedAsync(admin.ReportSurplusAsync(waiting.Header.Id, new(Key, product, 1))));
        Assert.Equal(HttpStatusCode.BadRequest, (await RefusedAsync(admin.ReportSurplusAsync(id, new(Key, product, 0)))).Status);
        Assert.Equal((HttpStatusCode.BadRequest, "Ürünü seçin."), await RefusedAsync(admin.ReportSurplusAsync(id, new(Key, Guid.Empty, 1))));
        Assert.Equal(HttpStatusCode.BadRequest, (await RefusedAsync(admin.ReportSurplusAsync(id, new(null, product, 1)))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await RefusedAsync(admin.ReportSurplusAsync(id, new(Key, product, 1, Note: new string('x', 501))))).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await RefusedAsync(admin.ReportSurplusAsync(Guid.NewGuid(), new(Key, product, 1)))).Status);
        Assert.Empty((await route.ReadAsync()).Surpluses);

        var report = await ReportedAsync(route, product, 1);
        Assert.Equal((HttpStatusCode.NotFound, TransferService.SurplusNotFoundMessage), await RefusedAsync(admin.AddSurplusAsync(id, Guid.NewGuid(), new(Key))));
        Assert.Equal(HttpStatusCode.NotFound, (await RefusedAsync(admin.RejectSurplusAsync(waiting.Header.Id, report.Id, "Yok"))).Status);
    }

    /// <summary>K8: the same form finds its own report, or its own movement; a key is not used for two.</summary>
    [Fact]
    public async Task A_repeated_form_writes_once()
    {
        var (route, product) = await ReceivedAsync();
        var (admin, id) = (route.Source.Admin, route.Document.Id);
        var form = new ReportSurplusRequest(Key, product, 2, Note: "Fazla");

        await WrittenAsync<TransferDetail>(admin.ReportSurplusAsync(id, form));
        var again = await WrittenAsync<TransferDetail>(admin.ReportSurplusAsync(id, form));
        var report = Assert.Single(again.Surpluses);
        Assert.Equal((HttpStatusCode.Conflict, StockPosting.KeyReusedMessage), await RefusedAsync(admin.ReportSurplusAsync(id, form with { Quantity = 3 })));

        var add = new AddSurplusRequest(Key, route.Source.Bin("A-01").Id);
        var first = await WrittenAsync<TransferOperationResult>(admin.AddSurplusAsync(id, report.Id, add));
        var second = await WrittenAsync<TransferOperationResult>(admin.AddSurplusAsync(id, report.Id, add));
        Assert.Equal((first.Operation.MovementId, true, first.Slip!.Code), (second.Operation.MovementId, second.Operation.AlreadyPosted, second.Slip!.Code));
        Assert.Equal((HttpStatusCode.Conflict, TransferService.SurplusResolvedMessage), await RefusedAsync(admin.AddSurplusAsync(id, report.Id, add with { IdempotencyKey = Key })));

        // The very same goods reported a second time are another report: the first one's key does not answer for it.
        var other = await ReportedAsync(route, product, 2);
        Assert.Equal((HttpStatusCode.Conflict, StockPosting.KeyReusedMessage), await RefusedAsync(admin.AddSurplusAsync(id, other.Id, add)));
        Assert.Equal((3m, 2m), (await route.Source.QuantityAsync(product, "A-01"), await route.AtSourceAsync(product, BinKind.InTransit)));
    }

    /// <summary>K18: the exit is held to allocations, counts and the stock like any other; a refusal leaves the report open and uses up no number.</summary>
    [Fact]
    public async Task Adding_is_held_to_what_the_sender_has_free_and_a_refusal_uses_up_no_number()
    {
        var (route, product) = await ReceivedAsync();
        var (admin, id, shelf) = (route.Source.Admin, route.Document.Id, route.Source.Bin("A-01").Id);
        var before = Assert.Single((await route.ReadAsync()).Slips).Code;
        var order = await route.Source.WriteOrderAsync(product, 4, 4);
        var report = await ReportedAsync(route, product, 3);

        using (var refused = await admin.AddSurplusAsync(id, report.Id, new AddSurplusRequest(Key, shelf)))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Contains("tahsisli", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        using var plain = await route.Source.OperatorAsync(Resolver);
        Assert.Equal((HttpStatusCode.Forbidden, StockPosting.OverrideMessage),
            await RefusedAsync(plain.AddSurplusAsync(id, report.Id, new AddSurplusRequest(Key, shelf, OverrideAllocation: true))));
        var tooMuch = await ReportedAsync(route, product, 6);
        Assert.Equal(HttpStatusCode.Conflict, (await RefusedAsync(admin.AddSurplusAsync(id, tooMuch.Id, new AddSurplusRequest(Key, shelf)))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await RefusedAsync(admin.AddSurplusAsync(id, report.Id, new AddSurplusRequest(Key, route.Target.Bin("B-01").Id)))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await RefusedAsync(admin.AddSurplusAsync(id, report.Id, new AddSurplusRequest(Key, route.Source.Area(BinKind.Damaged).Id)))).Status);

        // Nothing of the refused ones is left: closed as before, both reports open, the stock untouched.
        var stands = await route.ReadAsync();
        Assert.Equal((TransferStatus.Received, true, 1), (stands.Header.Status, stands.Header.ReceivedAt is not null, stands.Slips.Count));
        Assert.All(stands.Surpluses, s => Assert.Equal(TransferSurplusState.Open, s.State));
        Assert.Equal(4m, await route.Source.AllocatedAsync(order, product));

        var added = await WrittenAsync<TransferOperationResult>(admin.AddSurplusAsync(id, report.Id, new AddSurplusRequest(Key, shelf, OverrideAllocation: true)));
        Assert.Equal(2m, await route.Source.AllocatedAsync(order, product));
        Assert.Equal(Number(before) + 1, Number(added.Slip!.Code));

        static int Number(string code) => int.Parse(code[3..], System.Globalization.CultureInfo.InvariantCulture);
    }

    [Fact]
    public async Task A_shelf_being_counted_gives_no_surplus_goods()
    {
        var (route, product) = await ReceivedAsync();
        var report = await ReportedAsync(route, product, 1);
        await route.Source.Admin.StartedAsync(route.Source.Bin("A-01").Id);

        Assert.Equal((HttpStatusCode.BadRequest, CountLockPolicy.ExitMessage),
            await RefusedAsync(route.Source.Admin.AddSurplusAsync(route.Document.Id, report.Id, new AddSurplusRequest(Key, route.Source.Bin("A-01").Id))));
        Assert.Equal(TransferSurplusState.Open, (await route.ReadAsync()).Surpluses[0].State);
    }

    /// <summary>K15, K16: the receiver reports and reads what became of it, never the shelf or the stock; only the sender decides.</summary>
    [Fact]
    public async Task Each_side_does_its_own_part_and_the_receiver_never_sees_the_shelf()
    {
        var (route, product) = await ReceivedAsync();
        var id = route.Document.Id;
        using var receiving = await route.Target.OperatorAsync(Receiver);
        using var deciding = await route.Source.OperatorAsync(Resolver);
        using var both = await route.Target.OperatorAsync([.. Receiver, TransferPermissions.Resolve]);
        using var wrongSide = await route.Source.OperatorAsync([.. Receiver, TransferPermissions.Create]);
        using var watching = await route.Target.OperatorAsync(Receiver, BranchAccessLevel.View);

        foreach (var client in new[] { deciding, wrongSide, watching })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await RefusedAsync(client.ReportSurplusAsync(id, new(Key, product, 1)))).Status);
        }

        var first = (await WrittenAsync<TransferDetail>(receiving.ReportSurplusAsync(id, new(Key, product, 1)))).Surpluses[0];
        var second = (await WrittenAsync<TransferDetail>(receiving.ReportSurplusAsync(id, new(Key, product, 2)))).Surpluses[0];
        foreach (var client in new[] { receiving, both, wrongSide, watching })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await RefusedAsync(client.AddSurplusAsync(id, first.Id, new(Key)))).Status);
            Assert.Equal(HttpStatusCode.Forbidden, (await RefusedAsync(client.RejectSurplusAsync(id, first.Id, "Hayır"))).Status);
        }

        await WrittenAsync<TransferOperationResult>(deciding.AddSurplusAsync(id, first.Id, new(Key, route.Source.Bin("A-01").Id)));
        await WrittenAsync<TransferDetail>(deciding.RejectSurplusAsync(id, second.Id, "Bizden çıkmadı"));

        using var response = await receiving.GetAsync($"/api/transfers/{id}", Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.DoesNotContain("A-01", text, StringComparison.Ordinal);
        var seen = await receiving.TransferAsync(id);
        Assert.Equal([(TransferSurplusState.Rejected, "Bizden çıkmadı"), (TransferSurplusState.Added, null)], seen.Surpluses.Select(s => (s.State, s.Reason)));
        Assert.Null(seen.Steps[0].Lines[0].Place);
        Assert.Equal("A-01", (await deciding.TransferAsync(id)).Steps[0].Lines[0].Place);
    }

    /// <summary>K18: two people add it, or one adds and one rejects: one of them is written, and a repeated send of it is answered.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_report_is_decided_on_once(bool rejecting)
    {
        var (route, product) = await ReceivedAsync();
        var (admin, id) = (route.Source.Admin, route.Document.Id);
        await route.Source.ReceiveAsync(product, "A-02", 20);
        for (var round = 0; round < 12; round++)
        {
            var report = await ReportedAsync(route, product, 1);
            var stock = await route.AtSourceAsync(product, BinKind.Shelf);

            // Different shelves, so that the balances do not hold one behind the other.
            var responses = await StartLine.RunAsync(2, async i =>
            {
                await Task.Delay((round % 2 == i ? 1 : 0) * round, Ct);
                return i == 0 && rejecting
                    ? await admin.RejectSurplusAsync(id, report.Id, "Bizden çıkmadı")
                    : await admin.AddSurplusAsync(id, report.Id, new AddSurplusRequest(Key, route.Source.Bin(i == 0 || round >= 5 ? "A-02" : "A-01").Id));
            });

            Assert.Single(responses, r => r.IsSuccessStatusCode);
            Assert.All(responses.Where(r => !r.IsSuccessStatusCode), r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
            foreach (var response in responses)
            {
                response.Dispose();
            }

            var added = (await route.ReadAsync()).Surpluses.Single(s => s.Id == report.Id).State == TransferSurplusState.Added;
            Assert.Equal(stock - (added ? 1 : 0), await route.AtSourceAsync(product, BinKind.Shelf));
        }

        await route.Source.AssertLedgerMatchesBalancesAsync(product);
    }

    /// <summary>
    /// The last goods are taken over while surplus ones are added: whichever is first, the transfer ends on the way with the
    /// added goods, or closed with them taken over too; never closed over goods on the way.
    /// </summary>
    [Fact]
    public async Task A_transfer_is_never_closed_over_goods_just_added()
    {
        var shared = await TransferRoute.CreateAsync(factory);
        var (sent, extra) = ((await shared.Source.BearingAsync()).Id, (await shared.Source.BearingAsync()).Id);
        await shared.Source.ReceiveAsync(extra, "A-02", 20);
        var admin = shared.Source.Admin;
        for (var round = 0; round < 12; round++)
        {
            var route = shared.For(await shared.OpenedAsync(new TransferProduct(sent, 1)));
            var id = route.Document.Id;
            await route.PickedAsync(sent, 1, receive: true);
            var arrival = (await admin.DispatchedAsync(id)).Transfer.Arrival();
            var report = await ReportedAsync(route, extra, 1);

            var responses = await StartLine.RunAsync(2, async i =>
            {
                await Task.Delay((round % 2 == i ? 1 : 0) * round, Ct);
                return i == 0 ? await admin.ReceiveTransferAsync(id, arrival) : await admin.AddSurplusAsync(id, report.Id, new AddSurplusRequest(Key));
            });
            Assert.All(responses, r => Assert.True(r.IsSuccessStatusCode));
            foreach (var response in responses)
            {
                response.Dispose();
            }

            var stands = await route.ReadAsync();
            Assert.Equal((TransferStatus.OnTheWay, null, 1m), (stands.Header.Status, stands.Header.ReceivedAt, stands.Lines.Sum(l => l.OnTheWay)));
        }
    }

    [Fact]
    public async Task The_table_keeps_its_numbers_and_the_migration_goes_back_only_while_there_is_no_report() =>
        await GoesBackOnlyBeforeAsync(async route => await ReportedAsync(route, (await route.ReadAsync()).Lines[0].ProductId, 1));

    /// <summary>G-2: the version before knows neither kind of movement, with or without a report.</summary>
    [Theory]
    [InlineData(MovementKind.TransferLoss)]
    [InlineData(MovementKind.TransferReturn)]
    public async Task The_migration_does_not_go_back_over_missing_goods_decided_on(MovementKind kind) => await GoesBackOnlyBeforeAsync(async route =>
    {
        var (admin, id, goods) = (route.Source.Admin, route.Document.Id, (await route.ReadAsync()).Goods[0]);
        using var response = kind == MovementKind.TransferLoss
            ? await admin.LoseTransferAsync(id, new LoseTransferRequest(Key, [new(goods.ProductId, goods.ConditionId, 1)], "Yolda düşmüş"))
            : await admin.KeepTransferAsync(id, new KeepTransferRequest(Key, [new(goods.ProductId, goods.ConditionId, 1, route.Source.Bin("A-01").Id)], "Araca binmemiş"));
        Assert.True(response.IsSuccessStatusCode);
    });

    private static async Task GoesBackOnlyBeforeAsync(Func<TransferRoute, Task> writtenAsync)
    {
        Assert.Equal([("Open", 1), ("Added", 2), ("Rejected", 3)], Enum.GetValues<TransferSurplusState>().Select(s => (s.ToString(), (int)s)));
        await using var own = new OtomasyonApiFactory();
        var route = await TransferRoute.CreateAsync(own);
        var product = (await route.Source.BearingAsync()).Id;
        await TransferTableTests.MigrateAsync(own, "_AddDispatchSlips");
        await TransferTableTests.MigrateAsync(own, null);

        route = route.For(await route.OpenedAsync(new TransferProduct(product, 1)));
        await route.PickedAsync(product, 1, receive: true);
        await route.Source.Admin.DispatchedAsync(route.Document.Id);
        await writtenAsync(route);
        var reports = await ReportsAsync();

        var refused = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => TransferTableTests.MigrateAsync(own, "_AddDispatchSlips"));
        Assert.Equal(50006, refused.Number);
        Assert.Equal(reports, await ReportsAsync());

        Task<int> ReportsAsync() => route.Source.InventoryAsync(db => db.TransferSurpluses.CountAsync(Ct));
    }
}

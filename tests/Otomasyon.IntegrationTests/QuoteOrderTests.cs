using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Crm.Quotes;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.SharedKernel.Live;
using static Otomasyon.IntegrationTests.QuoteOrderTestData;
using static Otomasyon.IntegrationTests.QuoteTestData;

namespace Otomasyon.IntegrationTests;

/// <summary>Turning a quote into customer orders, whole or in part (CRM-07).</summary>
public sealed class QuoteOrderTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static readonly string[] Rights = [CrmPermissions.QuotesManage, InventoryPermissions.ReservationsCreate, InventoryPermissions.PriceView];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_whole_quote_becomes_an_order_at_its_net_prices_per_unit()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var box = await world.Admin.CreateUnitAsync();
        var (boxed, plain, other) = (await world.BearingAsync(units: [new ProductUnit(box.Id, 10)]), await world.BearingAsync(), await world.BearingAsync());
        await world.ReceiveAsync(boxed.Id, "A-01", 50);
        var customer = await world.Admin.CreateCustomerAsync();
        var quote = await world.SentQuoteAsync(
            customer,
            new SaveQuoteLine(boxed.Id, "Kutu", 3, box.Id, "EUR", 20, 100, 12.35m, 87.65m),
            Line(world, plain, 4, 7.1234m) with { Alternatives = [new(other.Id, "Muadil", "USD", 20, NetPrice: 6.5m)] });

        // A quote sets nothing aside.
        Assert.False(await world.InventoryAsync(db => db.Set<ProductAllocation>().AnyAsync(a => a.ProductId == boxed.Id && a.Quantity > 0, Ct)));
        Assert.Equal([3m, 4m], quote.Current.Lines.Select(l => l.OpenQuantity));

        var form = new OrderQuoteRequest(
            StockOperationTestData.NewKey(), quote.RowVersion, world.Branch.Id,
            [new(quote.Current.Lines[0].Id, 3), new(quote.Current.Lines[1].Alternatives[0].Id, 4)], Today.AddDays(5), Urgent: true, Note: " Acele ");
        var ordered = await world.Admin.OrderedAsync(quote, form);

        var row = Assert.Single(await world.OrdersOfAsync(customer));
        Assert.Equal(
            (CustomerOrderType.Order, world.Branch.Id, Today.AddDays(5), OrderPriority.Urgent, $"Teklif {quote.Code} / R1 – Acele"),
            (row.Type, row.BranchId, row.DeliveryDate, row.Priority, row.Note));
        Assert.Equal(
            new[] { (boxed.Id, (decimal?)30m, (Guid?)box.Id, (decimal?)3m, (decimal?)87.65m, "EUR", 30m), (other.Id, 4m, null, null, 6.5m, "USD", 0m) }.OrderBy(l => l.Id),
            (await world.OrderLinesAsync(row.Id)).Select(l => (Id: l.ProductId, l.Quantity, l.EnteredUnitId, l.EnteredQuantity, l.UnitPrice, l.Currency!, l.AllocatedQuantity)).OrderBy(l => l.Id));
        Assert.All(await world.OrderLinesAsync(row.Id), l => Assert.Null(l.Rate));

        Assert.Equal((QuoteStatus.Ordered, false, null), (ordered.Status, ordered.Expired, ordered.PendingOrder));
        Assert.Equal([0m, 0m], ordered.Current.Lines.Select(l => l.OpenQuantity));
        Assert.Null(ordered.Current.Lines[1].Alternatives[0].OpenQuantity);
        var made = Assert.Single(ordered.Orders);
        Assert.Equal(
            (1, QuoteOrderState.Open, row.Id, row.Code, world.Branch.Id, true, quote.CreatedByName),
            (made.RevisionNo, made.State, made.OrderId, made.OrderCode, made.BranchId, made.Urgent, made.CreatedByName));
        Assert.Equal(
            [(3m, 87.65m, "EUR", boxed.InternalCode, "Kutu", box.Name), (4m, 6.5m, "USD", other.InternalCode, "Muadil", world.Piece.Name)],
            made.Lines.Select(l => (l.Quantity, l.UnitPrice, l.Currency, l.Code!, l.Description, l.UnitName)));
        // The window finds the order of a lost answer in the quote, and takes no other form for it.
        var (window, lost) = (new Otomasyon.Web.Ui.Crm.QuoteOrderForm(quote), form with { Note = "Acele" });
        Assert.Equal(made.Id, window.MadeBy(lost, ordered)?.Id);
        Assert.All(
            [lost with { Note = "Yavaş" }, lost with { Urgent = false }, lost with { DeliveryDate = null }, lost with { Lines = [lost.Lines![0]] }, lost with { Lines = [lost.Lines![0], lost.Lines[1] with { Quantity = 3 }] }],
            other => Assert.Null(window.MadeBy(other, ordered)));
        var said = ordered.Events[^1];
        Assert.Equal((QuoteEventKind.Ordered, 1, row.Code, quote.CreatedByName), (said.Kind, said.RevisionNo, said.Note, said.ByName));

        // The answer was lost and the same is sent again; under the key nothing else is taken.
        Assert.Equivalent(ordered, await world.Admin.OrderedAsync(quote, form), strict: true);
        using var reused = await world.Admin.OrderAsync(ordered, form with { Urgent = false });
        await ConflictAsync(reused, QuoteWriter.KeyReusedMessage);
        Assert.Single(await world.OrdersOfAsync(customer));
    }

    [Fact]
    public async Task What_is_left_is_ordered_later_or_goes_into_the_next_revision()
    {
        var world = await StockWorld.CreateAsync(factory);
        var customer = await world.Admin.CreateCustomerAsync();
        var quote = await world.SentQuoteAsync(customer, Line(world, await world.BearingAsync()), Line(world, await world.BearingAsync(), 2));

        var part = await world.Admin.OrderedAsync(quote, OrderForm(world, quote, 4, 2));
        Assert.Equal(QuoteStatus.PartlyOrdered, part.Status);
        Assert.Equal([6m, 0m], part.Current.Lines.Select(l => l.OpenQuantity));

        foreach (var (quantity, field) in new[] { (6.5m, "lines[0].quantity"), (0m, "lines") })
        {
            using var refused = await world.Admin.OrderAsync(part, OrderForm(world, part, quantity, 0));
            Assert.Equal(field, (await StockOperationTestData.FieldErrorAsync(refused)).Field);
        }

        var revised = await world.Admin.DoneAsync(part, "revisions", part.RowVersion);
        Assert.Equal((6m, QuoteStatus.PartlyOrdered), (Assert.Single(revised.Current.Lines).Quantity, revised.Status));
        using (var blocked = await world.Admin.OrderAsync(revised, OrderForm(world, revised, 6)))
        {
            await ConflictAsync(blocked, QuoteOrdering.RevisionOpenMessage);
        }

        // Of the draft nothing is open yet; the revision before it still is the valid one.
        Assert.All(revised.Current.Lines, l => Assert.Null(l.OpenQuantity));
        Assert.Equal([6m, 0m], (await world.Admin.GetFromJsonAsync<QuoteRevisionInfo>(Address(quote, "revisions/1"), Ct))!.Lines.Select(l => l.OpenQuantity));

        var second = await world.Admin.SentAsync(revised);
        // What was open of R1 ended with R2.
        Assert.All((await world.Admin.GetFromJsonAsync<QuoteRevisionInfo>(Address(quote, "revisions/1"), Ct))!.Lines, l => Assert.Null(l.OpenQuantity));
        Assert.Equal([6m], second.Current.Lines.Select(l => l.OpenQuantity));
        // Orders of the first revision keep it "Kısmen", and its lines are no longer to be ordered.
        Assert.Equal(QuoteStatus.PartlyOrdered, second.Status);
        using (var old = await world.Admin.OrderAsync(second, OrderForm(world, second) with { Lines = [new(quote.Current.Lines[0].Id, 1)] }))
        {
            Assert.Equal("lines[0].lineId", (await StockOperationTestData.FieldErrorAsync(old)).Field);
        }

        var all = await world.Admin.OrderedAsync(second, OrderForm(world, second));
        Assert.Equal((QuoteStatus.Ordered, 2), (all.Status, all.Orders[1].RevisionNo));
        Assert.Equal([4m, 6m], all.Orders.Select(o => o.Lines[0].Quantity));

        // Everything is ordered: the next revision starts empty.
        Assert.Empty((await world.Admin.DoneAsync(all, "revisions", all.RowVersion)).Current.Lines);
    }

    [Fact]
    public async Task A_cancelled_order_is_shown_beside_the_quote_and_opens_nothing()
    {
        var world = await StockWorld.CreateAsync(factory);
        var quote = await world.SentQuoteAsync(await world.Admin.CreateCustomerAsync(), Line(world, await world.BearingAsync()));
        var order = Assert.Single((await world.Admin.OrderedAsync(quote, OrderForm(world, quote))).Orders);
        var version = (await world.OrderRowAsync(order.OrderId!.Value)).RowVersion;
        await world.Admin.ActedAsync(order.OrderId.Value, "cancel", new CancelOrderRequest(StockOperationTestData.NewKey(), version));

        var stands = await world.Admin.QuoteAsync(quote.Id);
        Assert.Equal((QuoteOrderState.Cancelled, QuoteStatus.Ordered, 0m), (stands.Orders[0].State, stands.Status, stands.Current.Lines[0].OpenQuantity));
    }

    /// <summary>Inventory refuses at the line of this form, and the quote is as open as before.</summary>
    [Fact]
    public async Task What_the_order_refuses_is_said_at_its_line_and_leaves_nothing_behind()
    {
        var world = await StockWorld.CreateAsync(factory);
        var customer = await world.Admin.CreateCustomerAsync();
        var box = await world.Admin.CreateUnitAsync();
        ProductUnit[] units = [new(box.Id, 10)];
        var good = await world.BearingAsync();
        var (passive, unitless, boxed) = (await world.BearingAsync(), await world.BearingAsync(units: units), await world.BearingAsync(units: units));
        var serial = await world.BearingAsync(tracking: TrackingType.Serial);
        SaveQuoteLine Boxed(ProductSummary card) => new(card.Id, "Kutu", 1, box.Id, "TRY", 20, NetPrice: 1);

        var sent = new Dictionary<string, QuoteDetail>
        {
            ["passive"] = await world.SentQuoteAsync(customer, Line(world, good), Line(world, passive)),
            ["serial"] = await world.SentQuoteAsync(customer, Line(world, good), Line(world, serial)),
            ["unit"] = await world.SentQuoteAsync(customer, Line(world, good), Boxed(unitless)),
            ["part"] = await world.SentQuoteAsync(customer, Line(world, good), Boxed(boxed)),
        };
        await ReportingModuleTests.ScalarAsync(factory, $"UPDATE catalog.Products SET IsActive = 0 WHERE Id = '{passive.Id}'; SELECT 1");
        await ReportingModuleTests.ScalarAsync(factory, $"DELETE catalog.ProductUnitLink WHERE ProductId = '{unitless.Id}'; SELECT 1");

        async Task RefusedAsync(QuoteDetail quote, OrderQuoteRequest form, string field)
        {
            using var response = await world.Admin.OrderAsync(quote, form);
            Assert.Equal(field, (await StockOperationTestData.FieldErrorAsync(response)).Field);
            var stands = await world.Admin.QuoteAsync(quote.Id);
            Assert.Equal((QuoteStatus.Sent, 0, quote.Events.Count), (stands.Status, stands.Orders.Count, stands.Events.Count));
            Assert.Equal(quote.Current.Lines.Select(l => l.OpenQuantity), stands.Current.Lines.Select(l => l.OpenQuantity));
        }

        await RefusedAsync(sent["passive"], OrderForm(world, sent["passive"]), "lines[1].quantity");
        await RefusedAsync(sent["serial"], OrderForm(world, sent["serial"]), "lines[1].productId");
        await RefusedAsync(sent["unit"], OrderForm(world, sent["unit"]), "lines[1].unitId");
        await RefusedAsync(sent["part"], OrderForm(world, sent["part"], 1, 0.25m), "lines[1].quantity");
        var part = await world.Admin.QuoteAsync(sent["part"].Id);
        await RefusedAsync(part, OrderForm(world, part) with { DeliveryDate = Today.AddDays(-1) }, "deliveryDate");
        part = await world.Admin.QuoteAsync(part.Id);
        await RefusedAsync(part, OrderForm(world, part) with { BranchId = Guid.NewGuid() }, "branchId");
        Assert.Empty(await world.OrdersOfAsync(customer));

        // The reason is gone: the same form under the same key makes its order now.
        var passed = await world.Admin.QuoteAsync(sent["passive"].Id);
        var form = OrderForm(world, passed);
        await RefusedAsync(passed, form, "lines[1].quantity");
        await ReportingModuleTests.ScalarAsync(factory, $"UPDATE catalog.Products SET IsActive = 1 WHERE Id = '{passive.Id}'; SELECT 1");
        await world.Admin.OrderedAsync(await world.Admin.QuoteAsync(passed.Id), form with { RowVersion = (await world.Admin.QuoteAsync(passed.Id)).RowVersion });
        Assert.Single(await world.OrdersOfAsync(customer));
    }

    [Fact]
    public async Task Ordering_needs_three_rights_and_the_location()
    {
        var world = await StockWorld.CreateAsync(factory);
        var customer = await world.Admin.CreateCustomerAsync();
        var quote = await world.SentQuoteAsync(customer, Line(world, await world.BearingAsync()));
        foreach (var missing in Rights)
        {
            using var user = await world.OperatorAsync([.. Rights.Except([missing]), CrmPermissions.QuotesView]);
            Assert.Equal(HttpStatusCode.Forbidden, (await user.OrderAsync(quote, OrderForm(world, quote))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await user.CompleteAsync(quote, Guid.NewGuid())).StatusCode);
        }

        using var viewer = await world.OperatorAsync(Rights, BranchAccessLevel.View);
        using var refused = await viewer.OrderAsync(quote, OrderForm(world, quote));
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        var problem = await StockOperationTestData.ProblemAsync(refused);
        Assert.Equal(("branchId", CustomerOrderService.NoChangeMessage), (problem.GetProperty("field").GetString(), problem.GetProperty("title").GetString()));
        quote = await world.Admin.QuoteAsync(quote.Id);
        Assert.Empty(quote.Orders);

        using var writer = await world.OperatorAsync(Rights);
        Assert.Equal(QuoteStatus.Ordered, (await writer.OrderedAsync(quote, OrderForm(world, quote))).Status);
        Assert.Equal(5m, Assert.Single(await world.OrderLinesAsync(Assert.Single(await world.OrdersOfAsync(customer)).Id)).UnitPrice);
    }

    /// <summary>The contract asks for itself: another caller of it does not go past the rights, and no price is dropped.</summary>
    [Fact]
    public async Task The_contract_of_the_orders_refuses_without_the_rights()
    {
        var world = await StockWorld.CreateAsync(factory);
        var customer = await world.Admin.CreateCustomerAsync();
        var form = new NewCustomerOrder(StockOperationTestData.NewKey(), world.Branch.Id, customer, [new((await world.BearingAsync()).Id, 1, UnitPrice: 5)]);
        foreach (var (held, message) in new[]
        {
            (InventoryPermissions.PriceView, CustomerOrders.NoCreateMessage), (InventoryPermissions.ReservationsCreate, CustomerOrders.NoPriceMessage),
        })
        {
            var (user, client) = await factory.SignedInWithAsync(world.Admin, "sozlesme." + StockOperationTestData.NewKey()[..8], held);
            client.Dispose();
            var result = await AsUser.RunAsync(factory, user.Id, services => services.GetRequiredService<ICustomerOrders>().CreateAsync(form, Ct));
            Assert.Equal((null, new CustomerOrderRefusal(403, message, null, false)), (result.Order, result.Refusal));
        }

        Assert.Empty(await world.OrdersOfAsync(customer));
    }

    [Fact]
    public async Task A_candidate_becomes_a_customer_only_with_the_order()
    {
        var world = await StockWorld.CreateAsync(factory);
        var candidate = await world.CreateCandidateAsync();
        var quote = await world.SentQuoteAsync(candidate, Line(world, await world.BearingAsync()));

        using (var refused = await world.Admin.OrderAsync(quote, OrderForm(world, quote) with { DeliveryDate = Today.AddDays(-1) }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }

        Assert.Equal((false, true), State(await world.Admin.PartyAsync(candidate)));
        // The order's own form takes no candidate, as before.
        using (var direct = await world.Admin.ReserveAsync(OrderTestData.Order(world, candidate, new OperationLine((await world.BearingAsync()).Id, 1))))
        {
            Assert.Equal(("partyId", PartyRules.NotCustomerMessage), await StockOperationTestData.FieldErrorAsync(direct));
        }

        quote = await world.Admin.QuoteAsync(quote.Id);
        await world.Admin.OrderedAsync(quote, OrderForm(world, quote));
        Assert.Equal((true, false), State(await world.Admin.PartyAsync(candidate)));

        static (bool, bool) State(PartySummary party) => (party.IsCustomer, party.IsCandidate);
    }

    [Fact]
    public async Task A_card_that_is_no_customer_any_more_or_passive_is_refused_before_the_order()
    {
        var world = await StockWorld.CreateAsync(factory);
        foreach (var (change, message) in new[] { ("IsCustomer = 0", QuoteOrdering.NotCustomerMessage), ("IsActive = 0", "Pasif bir cari seçilemez.") })
        {
            var customer = await world.Admin.CreateCustomerAsync();
            var quote = await world.SentQuoteAsync(customer, Line(world, await world.BearingAsync()));
            await ReportingModuleTests.ScalarAsync(factory, $"UPDATE parties.Parties SET {change} WHERE Id = '{customer}'; SELECT 1");

            using var refused = await world.Admin.OrderAsync(quote, OrderForm(world, quote));
            Assert.Equal(("partyId", message), await StockOperationTestData.FieldErrorAsync(refused));
            Assert.Empty(await world.OrdersOfAsync(customer));
            Assert.Null((await world.Admin.QuoteAsync(quote.Id)).PendingOrder);
        }
    }

    [Fact]
    public async Task The_same_card_twice_is_one_line_of_the_order_at_one_price_and_refused_at_two()
    {
        var world = await StockWorld.CreateAsync(factory);
        var customer = await world.Admin.CreateCustomerAsync();
        var card = await world.BearingAsync();
        var quote = await world.SentQuoteAsync(customer, Line(world, card, 3), Line(world, card, 4), Line(world, card, 1, 5.01m));

        using (var refused = await world.Admin.OrderAsync(quote, OrderForm(world, quote)))
        {
            Assert.Equal(("lines[2].lineId", QuoteOrderRules.SameCardMessage), await StockOperationTestData.FieldErrorAsync(refused));
        }

        var ordered = await world.Admin.OrderedAsync(quote, OrderForm(world, quote, 3, 4, 0));
        var line = Assert.Single(await world.OrderLinesAsync(ordered.Orders[0].OrderId));
        Assert.Equal((7m, 5m), (line.Quantity, line.UnitPrice));
        Assert.Equal([0m, 0m, 1m], ordered.Current.Lines.Select(l => l.OpenQuantity));
    }

    [Fact]
    public async Task A_free_text_line_is_ordered_once_it_is_tied_to_a_card()
    {
        var world = await StockWorld.CreateAsync(factory);
        var customer = await world.Admin.CreateCustomerAsync();
        var (card, metric) = (await world.BearingAsync(), await world.GreaseAsync(fractional: true));
        var form = Form(customer, Text(world.Piece.Id, "Özel burç", 5, 9) with { Alternatives = [new(null, "Başka burç", "USD", 20, NetPrice: 3)] }, Line(world, card));
        var quote = await world.Admin.SentAsync(await world.Admin.CreateQuoteAsync(form));
        var (text, other) = (quote.Current.Lines[0], quote.Current.Lines[0].Alternatives[0]);

        using (var untied = await world.Admin.OrderAsync(quote, OrderForm(world, quote, 1, 0)))
        {
            Assert.Equal(("lines[0].productId", QuoteOrderRules.TieFirstMessage), await StockOperationTestData.FieldErrorAsync(untied));
        }

        foreach (var (line, product) in new[] { (text.Id, metric.Id), (text.Id, Guid.NewGuid()), (quote.Current.Lines[1].Id, card.Id) })
        {
            using var wrong = await world.Admin.TieAsync(quote, line, product);
            Assert.Equal("productId", (await StockOperationTestData.FieldErrorAsync(wrong)).Field);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await world.Admin.TieAsync(quote, Guid.NewGuid(), card.Id)).StatusCode);

        var tied = await ReadAsync(await world.Admin.TieAsync(quote, text.Id, card.Id));
        Assert.Equal((card.Id, card.InternalCode), (tied.Current.Lines[0].OrderProductId, tied.Current.Lines[0].OrderProductCode));
        Assert.Equal((QuoteEventKind.CardTied, 1, $"Özel burç → {card.InternalCode}"), (tied.Events[^1].Kind, tied.Events[^1].RevisionNo, tied.Events[^1].Note));
        // The same sent again is done once; another one on the old version is stale.
        Assert.Equivalent(tied, await ReadAsync(await world.Admin.TieAsync(quote, text.Id, card.Id)), strict: true);
        await ConflictAsync(await world.Admin.TieAsync(quote, text.Id, null), QuoteActionTests.Changed);
        var both = await ReadAsync(await world.Admin.TieAsync(tied, other.Id, card.Id));

        var ordered = await world.Admin.OrderedAsync(both, OrderForm(world, both) with { Lines = [new(text.Id, 2)] });
        Assert.Equal((card.Id, 2m, 9m), Assert.Single((await world.OrderLinesAsync(ordered.Orders[0].OrderId)).Select(l => (l.ProductId, l.Quantity, l.UnitPrice))));

        // The card goes along into the next revision and through a save of its draft; a save without it unties the line.
        var revised = await world.Admin.DoneAsync(ordered, "revisions", ordered.RowVersion);
        Assert.Equal((3m, card.Id, card.Id), (revised.Current.Lines[0].Quantity, revised.Current.Lines[0].OrderProductId, revised.Current.Lines[0].Alternatives[0].OrderProductId));
        using (var draft = await world.Admin.TieAsync(revised, revised.Current.Lines[0].Id, null))
        {
            await ConflictAsync(draft, QuoteActions.TieInDraftMessage);
        }

        // The editor sends both back as it read them.
        revised = await world.Admin.SavedDraftAsync(revised, new Otomasyon.Web.Ui.Crm.QuoteDraftModel(revised, 20m).ToRequest(mayChooseContact: true));
        Assert.Equal((card.Id, card.Id), (revised.Current.Lines[0].OrderProductId, revised.Current.Lines[0].Alternatives[0].OrderProductId));

        SaveQuoteLine Tied(Guid? main, Guid? alternative) =>
            form.Lines![0] with { Quantity = 3, OrderProductId = main, Alternatives = [form.Lines[0].Alternatives![0] with { OrderProductId = alternative }] };
        var saved = await world.Admin.SavedDraftAsync(revised, form with { Lines = [Tied(card.Id, null), form.Lines![1] with { OrderProductId = metric.Id }] });
        Assert.Equal((card.Id, null, null), (saved.Current.Lines[0].OrderProductId, saved.Current.Lines[0].Alternatives[0].OrderProductId, saved.Current.Lines[1].OrderProductId));
        foreach (var (line, field) in new[] { (Tied(metric.Id, null), "lines[0].orderProductId"), (Tied(null, metric.Id), "lines[0].alternatives[0].orderProductId") })
        {
            using var wrong = await world.Admin.SaveDraftAsync(saved, form with { Lines = [line] });
            Assert.Equal(field, (await StockOperationTestData.FieldErrorAsync(wrong)).Field);
        }
    }

    [Fact]
    public async Task A_line_with_the_longest_text_is_tied_and_untied()
    {
        var world = await StockWorld.CreateAsync(factory);
        var card = await world.BearingAsync();
        var quote = await world.SentQuoteAsync(
            await world.Admin.CreateCustomerAsync(), Text(world.Piece.Id, new string('u', QuoteLimits.Description), 5, 9));

        var tied = await ReadAsync(await world.Admin.TieAsync(quote, quote.Current.Lines[0].Id, card.Id));
        Assert.EndsWith($"… → {card.InternalCode}", tied.Events[^1].Note, StringComparison.Ordinal);
        var untied = await ReadAsync(await world.Admin.TieAsync(tied, tied.Current.Lines[0].Id, null));
        Assert.Null(untied.Current.Lines[0].OrderProductId);
    }

    /// <summary>An expired quote is ordered all the same: the screen warns.</summary>
    [Fact]
    public async Task An_expired_quote_is_ordered_and_a_closed_or_unsent_one_is_not()
    {
        var world = await StockWorld.CreateAsync(factory);
        var customer = await world.Admin.CreateCustomerAsync();
        var draft = await world.Admin.CreateQuoteAsync(Form(customer, Line(world, await world.BearingAsync()), Line(world, await world.BearingAsync())));
        using (var unsent = await world.Admin.OrderAsync(draft, OrderForm(world, draft)))
        {
            await ConflictAsync(unsent, QuoteOrdering.NotSentMessage);
        }

        await MarkSentAsync(factory, draft.Id, validDays: -1);
        var expired = await world.Admin.QuoteAsync(draft.Id);
        Assert.Equal(QuoteStatus.Expired, expired.Status);
        using (var blind = await world.Admin.OrderAsync(expired, OrderForm(world, expired) with { RowVersion = null }))
        {
            Assert.Equal("rowVersion", (await StockOperationTestData.FieldErrorAsync(blind)).Field);
        }

        using (var wordy = await world.Admin.OrderAsync(expired, OrderForm(world, expired) with { Note = new string('n', QuoteLimits.OrderNote + 1) }))
        {
            Assert.Equal("note", (await StockOperationTestData.FieldErrorAsync(wordy)).Field);
        }

        var part = await world.Admin.OrderedAsync(expired, OrderForm(world, expired, 10, 0));
        Assert.Equal((QuoteStatus.PartlyOrdered, true), (part.Status, part.Expired));

        var closed = await ReadAsync(await world.Admin.CloseAsync(part, new(QuoteCloseKind.Closed)));
        using var refused = await world.Admin.OrderAsync(closed, OrderForm(world, closed, 0, 1));
        await ConflictAsync(refused, QuoteActions.ClosedMessage);
        using var missing = await world.Admin.OrderAsync(closed with { Id = Guid.NewGuid() }, OrderForm(world, closed));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Of_two_users_ordering_at_once_one_makes_the_order()
    {
        var world = await StockWorld.CreateAsync(factory);
        using var other = await world.OperatorAsync(Rights);
        for (var round = 0; round < 5; round++)
        {
            var customer = await world.Admin.CreateCustomerAsync();
            var quote = await world.SentQuoteAsync(customer, Line(world, await world.BearingAsync()));
            HttpClient[] users = [world.Admin, other];

            var answers = await StartLine.RunAsync(2, i => users[i].OrderAsync(quote, OrderForm(world, quote, 6)));

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], answers.Select(a => a.StatusCode).Order());
            Assert.Single(await world.OrdersOfAsync(customer));
            var stands = await world.Admin.QuoteAsync(quote.Id);
            Assert.Equal((4m, 1, null), (stands.Current.Lines[0].OpenQuantity, stands.Events.Count(e => e.Kind == QuoteEventKind.Ordered), stands.PendingOrder));
        }
    }

    /// <summary>One user tapping again and again: every answer is the quote with the one order.</summary>
    [Fact]
    public async Task One_form_sent_many_times_at_once_makes_one_order()
    {
        var world = await StockWorld.CreateAsync(factory);
        var customer = await world.Admin.CreateCustomerAsync();
        var quote = await world.SentQuoteAsync(customer, Line(world, await world.BearingAsync()));
        var form = OrderForm(world, quote, 6);

        var answers = await StartLine.RunAsync(6, _ => world.Admin.OrderAsync(quote, form));

        Assert.All(answers, a => Assert.Equal(HttpStatusCode.OK, a.StatusCode));
        Assert.Single(await world.OrdersOfAsync(customer));
        var stands = await world.Admin.QuoteAsync(quote.Id);
        Assert.Equal((4m, 1, 1), (stands.Current.Lines[0].OpenQuantity, stands.Orders.Count, stands.Events.Count(e => e.Kind == QuoteEventKind.Ordered)));
    }

    [Theory]
    [InlineData("revisions")]
    [InlineData("close")]
    [InlineData("card")]
    public async Task Of_an_order_and_a_revising_or_closing_at_once_one_is_done(string action)
    {
        var world = await StockWorld.CreateAsync(factory);
        for (var round = 0; round < 8; round++)
        {
            var customer = await world.Admin.CreateCustomerAsync();
            // Tying is the one action that changes what an order takes: the line has a card already and gets another one.
            var (before, after) = (await world.BearingAsync(), await world.BearingAsync());
            var quote = await world.SentQuoteAsync(customer, action == "card" ? Text(world.Piece.Id, "Burç", 10, 9) : Line(world, before));
            quote = action == "card" ? await ReadAsync(await world.Admin.TieAsync(quote, quote.Current.Lines[0].Id, before.Id)) : quote;

            var answers = await StartLine.RunAsync(2, i =>
                i == 0 ? world.Admin.OrderAsync(quote, OrderForm(world, quote, 6))
                : action == "card" ? world.Admin.TieAsync(quote, quote.Current.Lines[0].Id, after.Id)
                : action == "close" ? world.Admin.CloseAsync(quote, new(QuoteCloseKind.Lost))
                : world.Admin.ActAsync(quote, action, quote.RowVersion));

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], answers.Select(a => a.StatusCode).Order());
            var ordered = answers[0].StatusCode == HttpStatusCode.OK;
            var stands = await world.Admin.QuoteAsync(quote.Id);
            Assert.Equal((ordered ? 1 : 0, ordered ? 1 : 0, null), ((await world.OrdersOfAsync(customer)).Count, stands.Orders.Count, stands.PendingOrder));
            if (action == "card")
            {
                Assert.Equal(ordered ? before.Id : after.Id, stands.Current.Lines[0].OrderProductId);
                Assert.All(stands.Orders, o => Assert.Equal(before.Id, Assert.Single(o.Lines).ProductId));
                continue;
            }

            Assert.Equal(ordered, stands.CloseKind is null && stands.DraftRevisionNo is null);
        }
    }

    /// <summary>Read with the draft beside it, the quote is ordered neither before the draft is gone nor on what was read then.</summary>
    [Fact]
    public async Task An_order_against_the_deletion_of_the_draft_is_refused()
    {
        var world = await StockWorld.CreateAsync(factory);
        var customer = await world.Admin.CreateCustomerAsync();
        for (var round = 0; round < 5; round++)
        {
            var sent = await world.SentQuoteAsync(customer, Line(world, await world.BearingAsync()));
            var open = await world.Admin.DoneAsync(sent, "revisions", sent.RowVersion);
            var form = OrderForm(world, sent) with { RowVersion = open.RowVersion };

            var answers = await StartLine.RunAsync(2, i => i == 0 ? world.Admin.OrderAsync(open, form) : world.Admin.DiscardAsync(open));

            Assert.Equal([HttpStatusCode.Conflict, HttpStatusCode.OK], answers.Select(a => a.StatusCode));
            var left = await world.Admin.QuoteAsync(sent.Id);
            Assert.Equal(QuoteStatus.Ordered, (await world.Admin.OrderedAsync(left, OrderForm(world, left))).Status);
        }
    }

    private static async Task ConflictAsync(HttpResponseMessage response, string message)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(message, (await StockOperationTestData.ProblemAsync(response)).GetProperty("detail").GetString());
    }
}

/// <summary>The way to the order is cut after each step: what is left is completed, by whatever comes next, into exactly one order.</summary>
public sealed class QuoteOrderCutTests(CutOrderApiFactory factory) : IClassFixture<CutOrderApiFactory>
{
    public static TheoryData<OrderCut, string> Ways
    {
        get
        {
            var ways = new TheoryData<OrderCut, string>();
            foreach (var cut in new[] { OrderCut.AfterPending, OrderCut.AfterOrder, OrderCut.AfterCustomer })
            {
                foreach (var way in new[] { "complete", "again", "another" })
                {
                    ways.Add(cut, way);
                }
            }

            return ways;
        }
    }

    [Theory]
    [MemberData(nameof(Ways))]
    public async Task What_was_cut_is_completed_into_one_order(OrderCut cut, string way)
    {
        var world = await StockWorld.CreateAsync(factory);
        var candidate = await world.CreateCandidateAsync();
        var quote = await world.SentQuoteAsync(candidate, Line(world, await world.BearingAsync()));
        var form = OrderForm(world, quote, 6) with { Note = "Yarım" };

        await CutAsync(cut, () => world.Admin.OrderAsync(quote, form));

        var half = await world.Admin.QuoteAsync(quote.Id);
        var pending = half.PendingOrder!;
        Assert.Equal((QuoteOrderState.Pending, null, null, 6m), (pending.State, pending.OrderId, pending.OrderCode, pending.Lines[0].Quantity));
        // Taken already, but no order yet that the quote knows of.
        Assert.Equal((QuoteStatus.Sent, 4m, quote.Events.Count), (half.Status, half.Current.Lines[0].OpenQuantity, half.Events.Count));
        Assert.Equal(cut == OrderCut.AfterPending ? 0 : 1, (await world.OrdersOfAsync(candidate)).Count);
        Assert.Equal(cut == OrderCut.AfterCustomer, (await world.Admin.PartyAsync(candidate)).IsCustomer);
        foreach (var refused in new[]
        {
            await world.Admin.ActAsync(half, "revisions", half.RowVersion), await world.Admin.CloseAsync(half, new(QuoteCloseKind.Lost)),
        })
        {
            Assert.Equal((HttpStatusCode.Conflict, QuoteActions.PendingMessage),
                (refused.StatusCode, (await StockOperationTestData.ProblemAsync(refused)).GetProperty("detail").GetString()));
        }

        var done = await ReadAsync(await (way switch
        {
            "complete" => world.Admin.CompleteAsync(half, pending.Id),
            "again" => world.Admin.OrderAsync(quote, form),
            _ => world.Admin.OrderAsync(half, OrderForm(world, half, 3)),
        }));

        var another = way == "another";
        var orders = await world.OrdersOfAsync(candidate);
        Assert.Equal(another ? 2 : 1, orders.Count);
        Assert.Equal((another ? [6m, 3m] : [6m]), (await Task.WhenAll(orders.Select(o => world.OrderLinesAsync(o.Id)))).Select(l => Assert.Single(l).Quantity!.Value));
        Assert.Equal($"Teklif {quote.Code} / R1 – Yarım", orders[0].Note);
        Assert.Equal(orders.Select(o => (Guid?)o.Id), done.Orders.Select(o => o.OrderId));
        Assert.Equal(orders.Select(o => o.Code), done.Events.Where(e => e.Kind == QuoteEventKind.Ordered).Select(e => e.Note));
        Assert.Equal((QuoteStatus.PartlyOrdered, null, another ? 1m : 4m), (done.Status, done.PendingOrder, done.Current.Lines[0].OpenQuantity));
        var party = await world.Admin.PartyAsync(candidate);
        Assert.Equal((true, false), (party.IsCustomer, party.IsCandidate));

        // Completing it once more, or the first form again, changes nothing.
        Assert.Equivalent(done, await ReadAsync(await world.Admin.CompleteAsync(done, pending.Id)), strict: true);
        Assert.Equivalent(done, await world.Admin.OrderedAsync(quote, form), strict: true);
    }

    /// <summary>Two people complete it at once: one order, and both hear of it.</summary>
    [Fact]
    public async Task It_is_completed_once_however_many_try()
    {
        var world = await StockWorld.CreateAsync(factory);
        var customer = await world.Admin.CreateCustomerAsync();
        var quote = await world.SentQuoteAsync(customer, Line(world, await world.BearingAsync()));
        await CutAsync(OrderCut.AfterPending, () => world.Admin.OrderAsync(quote, OrderForm(world, quote)));
        var pending = (await world.Admin.QuoteAsync(quote.Id)).PendingOrder!;

        var answers = await StartLine.RunAsync(5, _ => world.Admin.CompleteAsync(quote, pending.Id));

        Assert.All(answers, a => Assert.Equal(HttpStatusCode.OK, a.StatusCode));
        Assert.Single(await world.OrdersOfAsync(customer));
        Assert.Single((await world.Admin.QuoteAsync(quote.Id)).Events, e => e.Kind == QuoteEventKind.Ordered);
    }

    /// <summary>Whoever may not work at the location completes nothing, and throws nothing away either, whether the order exists or not.</summary>
    [Theory]
    [InlineData(OrderCut.AfterPending)]
    [InlineData(OrderCut.AfterOrder)]
    public async Task One_without_the_location_leaves_it_as_it_is(OrderCut cut)
    {
        var world = await StockWorld.CreateAsync(factory);
        var customer = await world.Admin.CreateCustomerAsync();
        var quote = await world.SentQuoteAsync(customer, Line(world, await world.BearingAsync()));
        await CutAsync(cut, () => world.Admin.OrderAsync(quote, OrderForm(world, quote, 6)));
        var half = await world.Admin.QuoteAsync(quote.Id);
        using var other = await world.OperatorAsync(
            [CrmPermissions.QuotesManage, InventoryPermissions.ReservationsCreate, InventoryPermissions.PriceView], BranchAccessLevel.View);

        using var refused = await other.CompleteAsync(half, half.PendingOrder!.Id);
        using var begun = await other.OrderAsync(half, OrderForm(world, half, 1));

        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (refused.StatusCode, begun.StatusCode));
        Assert.Equivalent(half, await world.Admin.QuoteAsync(quote.Id), strict: true);
        await ReadAsync(await world.Admin.CompleteAsync(half, half.PendingOrder.Id));
        Assert.Single(await world.OrdersOfAsync(customer));
    }

    /// <summary>The order cannot be made any more: the refusal names the line in words, the quantity is open again, and nothing new is begun.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_cannot_be_completed_is_taken_away_and_said(bool byAnother)
    {
        var world = await StockWorld.CreateAsync(factory);
        var customer = await world.Admin.CreateCustomerAsync();
        var card = await world.BearingAsync();
        var quote = await world.SentQuoteAsync(customer, Line(world, await world.BearingAsync()), Line(world, card));
        await CutAsync(OrderCut.AfterPending, () => world.Admin.OrderAsync(quote, OrderForm(world, quote, 1, 6)));
        await ReportingModuleTests.ScalarAsync(factory, $"UPDATE catalog.Products SET IsActive = 0 WHERE Id = '{card.Id}'; SELECT 1");
        var half = await world.Admin.QuoteAsync(quote.Id);

        using var refused = byAnother
            ? await world.Admin.OrderAsync(half, OrderForm(world, half, 1, 0))
            : await world.Admin.CompleteAsync(half, half.PendingOrder!.Id);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.StartsWith($"Yarım kalan sipariş tamamlanamadı: {card.InternalCode}: Pasif karta", (await StockOperationTestData.ProblemAsync(refused)).GetProperty("detail").GetString());
        var stands = await world.Admin.QuoteAsync(quote.Id);
        Assert.Empty(stands.Orders);
        Assert.Equal([10m, 10m], stands.Current.Lines.Select(l => l.OpenQuantity));
        Assert.Empty(await world.OrdersOfAsync(customer));
        using var gone = await world.Admin.CompleteAsync(half, half.PendingOrder!.Id);
        Assert.Equal(QuoteOrdering.GoneMessage, (await StockOperationTestData.ProblemAsync(gone)).GetProperty("detail").GetString());
    }

    /// <summary>The order exists: what has become of its card and its delivery date since does not matter to whoever completes it.</summary>
    [Fact]
    public async Task An_order_that_exists_is_completed_by_another_though_it_could_not_be_made_today()
    {
        var world = await StockWorld.CreateAsync(factory);
        var candidate = await world.CreateCandidateAsync();
        var card = await world.BearingAsync();
        var quote = await world.SentQuoteAsync(candidate, Line(world, card));
        await CutAsync(OrderCut.AfterOrder, () => world.Admin.OrderAsync(quote, OrderForm(world, quote)));
        await ReportingModuleTests.ScalarAsync(factory, $"UPDATE catalog.Products SET IsActive = 0 WHERE Id = '{card.Id}'; SELECT 1");
        using var other = await world.OperatorAsync([CrmPermissions.QuotesManage, InventoryPermissions.ReservationsCreate, InventoryPermissions.PriceView]);

        var half = await world.Admin.QuoteAsync(quote.Id);
        var done = await ReadAsync(await other.CompleteAsync(half, half.PendingOrder!.Id));

        Assert.Equal((QuoteStatus.Ordered, null), (done.Status, done.PendingOrder));
        Assert.Equal(done.Orders[0].OrderId, Assert.Single(await world.OrdersOfAsync(candidate)).Id);
        Assert.True((await world.Admin.PartyAsync(candidate)).IsCustomer);
    }

    /// <summary>Somebody else completes the one that was cut and ties another card, between the two steps of a new order: that one would take a card nobody saw.</summary>
    [Fact]
    public async Task A_new_order_goes_on_only_when_it_completed_the_earlier_one_itself()
    {
        var world = await StockWorld.CreateAsync(factory);
        var customer = await world.Admin.CreateCustomerAsync();
        var (seen, unseen) = (await world.BearingAsync(), await world.BearingAsync());
        var quote = await world.SentQuoteAsync(customer, Text(world.Piece.Id, "Burç", 10, 9));
        quote = await ReadAsync(await world.Admin.TieAsync(quote, quote.Current.Lines[0].Id, seen.Id));
        await CutAsync(OrderCut.AfterPending, () => world.Admin.OrderAsync(quote, OrderForm(world, quote, 6)));
        var half = await world.Admin.QuoteAsync(quote.Id);
        factory.Cuts.BeforeSecondStep = async () =>
        {
            var done = await ReadAsync(await world.Admin.CompleteAsync(half, half.PendingOrder!.Id));
            await ReadAsync(await world.Admin.TieAsync(done, done.Current.Lines[0].Id, unseen.Id));
        };

        Assert.Equal(
            (HttpStatusCode.Conflict, QuoteActionTests.Changed),
            await world.Admin.OrderAsync(half, OrderForm(world, half, 3)) is var late ? (late.StatusCode, (await StockOperationTestData.ProblemAsync(late)).GetProperty("detail").GetString()) : default);

        Assert.Null(factory.Cuts.BeforeSecondStep);
        Assert.Equal(seen.Id, Assert.Single(Assert.Single((await world.Admin.QuoteAsync(quote.Id)).Orders).Lines).ProductId);
        Assert.Single(await world.OrdersOfAsync(customer));
    }

    /// <summary>An open page that reads in between would show an order that was never cut.</summary>
    [Fact]
    public async Task The_other_screens_hear_of_an_order_when_it_is_made_or_cut_and_not_before()
    {
        var world = await StockWorld.CreateAsync(factory);
        var customer = await world.Admin.CreateCustomerAsync();
        var quote = await world.SentQuoteAsync(customer, Line(world, await world.BearingAsync()));
        int Heard() => factory.Cuts.Signals.Count(s => s.Topic == LiveTopic.Quotes && s.DocumentId == quote.Id);
        var (before, meanwhile) = (Heard(), -1);
        factory.Cuts.Meanwhile = () =>
        {
            meanwhile = Heard();
            return Task.CompletedTask;
        };

        var part = await world.Admin.OrderedAsync(quote, OrderForm(world, quote, 2));
        Assert.Equal((before, before + 1), (meanwhile, Heard()));

        await CutAsync(OrderCut.AfterPending, () => world.Admin.OrderAsync(part, OrderForm(world, part, 3)));
        Assert.Equal(before + 2, Heard());
        var half = await world.Admin.QuoteAsync(quote.Id);
        await ReadAsync(await world.Admin.CompleteAsync(half, half.PendingOrder!.Id));
        Assert.Equal(before + 3, Heard());

        // A refusal takes the row away again, and its quantity was gone for a moment.
        var left = await world.Admin.QuoteAsync(quote.Id);
        using var refused = await world.Admin.OrderAsync(left, OrderForm(world, left, 1) with { DeliveryDate = Today.AddDays(-1) });
        Assert.Equal((HttpStatusCode.BadRequest, before + 4), (refused.StatusCode, Heard()));
    }

    /// <summary>"Müşteri değil" was chosen on the card between the order and the conversion: the order stands, so the quote names it.</summary>
    [Fact]
    public async Task An_order_whose_card_stopped_being_a_candidate_in_between_is_still_the_quotes()
    {
        var world = await StockWorld.CreateAsync(factory);
        var candidate = await world.CreateCandidateAsync();
        var quote = await world.SentQuoteAsync(candidate, Line(world, await world.BearingAsync()));
        factory.Cuts.Meanwhile = () => ReportingModuleTests.ScalarAsync(factory, $"UPDATE parties.Parties SET IsCandidate = 0 WHERE Id = '{candidate}'; SELECT 1");

        var ordered = await world.Admin.OrderedAsync(quote, OrderForm(world, quote));

        Assert.Equal((QuoteStatus.Ordered, null), (ordered.Status, ordered.PendingOrder));
        Assert.Contains("cari müşteri yapılamadı", ordered.Events[^1].Note, StringComparison.Ordinal);
        Assert.False((await world.Admin.PartyAsync(candidate)).IsCustomer);
    }

    private async Task CutAsync(OrderCut cut, Func<Task<HttpResponseMessage>> request)
    {
        factory.Cuts.Next = cut;
        try
        {
            using var response = await request();
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        }
        catch (CutException)
        {
            // The test server hands an exception nobody caught to the client.
        }

        Assert.Equal(OrderCut.None, factory.Cuts.Next);
    }
}

using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Crm.Persistence;
using Otomasyon.Modules.Crm.Quotes;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.SharedKernel;
using static Otomasyon.IntegrationTests.QuoteOrderTestData;
using static Otomasyon.IntegrationTests.QuoteTestData;

namespace Otomasyon.IntegrationTests;

/// <summary>Teklifler (CRM-08): the list, the counts of a company card and the Excel file.</summary>
public sealed class QuoteListTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const string Export = "/api/excel/exports/teklifler";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// The list, its filter and the counts say of every quote what the quote itself says, which comes from the one rule; the quotes
    /// stand at every status and at the edges between them.
    /// </summary>
    [Fact]
    public async Task The_list_the_filter_and_the_counts_agree_with_the_quote_at_every_status()
    {
        var world = await StockWorld.CreateAsync(factory);
        var admin = world.Admin;
        var customer = await admin.CreateCustomerAsync();
        var (first, second, offered) = (await world.BearingAsync(), await world.BearingAsync(), await world.BearingAsync());
        SaveQuoteLine[] lines = [Line(world, first), Line(world, second, 2) with { Alternatives = [new(offered.Id, "Muadil", "TRY", 20, NetPrice: 4)] }];
        var expected = new Dictionary<Guid, QuoteStatus>();

        Add(QuoteStatus.Draft, await admin.CreateQuoteAsync(Form(customer, lines)));
        Add(QuoteStatus.Draft, await admin.CreateQuoteAsync(Form(customer)));
        Add(QuoteStatus.Sent, await SentAsync());
        Add(QuoteStatus.Sent, await SentAsync(0));
        Add(QuoteStatus.Sent, await RevisedAsync(await SentAsync()));
        Add(QuoteStatus.Expired, await SentAsync(-1));
        // The draft beside it is valid for weeks, but the customer holds the revision that is over.
        Add(QuoteStatus.Expired, await RevisedAsync(await SentAsync(-1)));
        Add(QuoteStatus.PartlyOrdered, await OrderedAsync(await SentAsync(), 4, 2));
        Add(QuoteStatus.PartlyOrdered, await OrderedAsync(await SentAsync(-1), 4, 0));
        Add(QuoteStatus.Ordered, await OrderedAsync(await SentAsync()));
        Add(QuoteStatus.Ordered, await OrderedAsync(await SentAsync(-1)));

        // An order of an alternative takes of its group; orders of an older revision count, its open quantity does not.
        var offer = await SentAsync();
        Add(QuoteStatus.Ordered, await admin.OrderedAsync(offer, OrderForm(world, offer) with
        {
            Lines = [new(offer.Current.Lines[0].Id, 10), new(offer.Current.Lines[1].Alternatives[0].Id, 2)],
        }));
        var next = await admin.SentAsync(await RevisedAsync(await OrderedAsync(await SentAsync(), 8, 0)));
        Add(QuoteStatus.PartlyOrdered, next);
        // R1 took 8 and R2 holds 4: added over the whole quote, the 1 of R2 would be enough to fill it.
        Add(QuoteStatus.PartlyOrdered, await OrderedAsync(await admin.SentAsync(await RevisedAsync(await OrderedAsync(await SentAsync(), 8, 0))), 1, 0));
        Add(QuoteStatus.Ordered, await OrderedAsync(await admin.SentAsync(await RevisedAsync(await OrderedAsync(await SentAsync(), 4, 0)))));

        // Two orders of one revision fill it together, and the first of them alone does not.
        var metre = await admin.CreateMetreAsync();
        var cable = await world.BearingAsync(units: [new ProductUnit(metre.Id, 100)]);
        foreach (var (rest, status) in new[] { (7.5m, QuoteStatus.Ordered), (7.25m, QuoteStatus.PartlyOrdered) })
        {
            var inParts = await admin.SentAsync(await admin.CreateQuoteAsync(Form(customer, Line(world, cable) with { UnitId = metre.Id })));
            Add(status, await OrderedAsync(await OrderedAsync(inParts, 2.5m), rest));
        }

        // What is pending is no order yet.
        var pending = await SentAsync();
        await PendingAsync(world, pending);
        Add(QuoteStatus.Sent, pending);
        var half = await OrderedAsync(await SentAsync(), 4, 0);
        await PendingAsync(world, half);
        Add(QuoteStatus.PartlyOrdered, half);

        Add(QuoteStatus.Lost, await ClosedAsync(await SentAsync(), new(QuoteCloseKind.Lost, QuoteLossReason.DeliveryTime)));
        Add(QuoteStatus.Lost, await ClosedAsync(await OrderedAsync(await SentAsync(-1), 4, 0), new(QuoteCloseKind.Lost)));
        Add(QuoteStatus.Closed, await ClosedAsync(await SentAsync(-1), new(QuoteCloseKind.Closed, Note: "Vazgeçildi")));
        Add(QuoteStatus.Closed, await ClosedAsync(await OrderedAsync(await SentAsync()), new(QuoteCloseKind.Closed)));

        var all = await ListAsync(admin, $"partyId={customer}");
        Assert.Equal(expected.Count, all.Total);
        foreach (var item in all.Items)
        {
            var quote = await admin.QuoteAsync(item.Id);
            Assert.Equal((expected[item.Id], expected[item.Id]), (quote.Status, item.Status));
            Assert.Equal((quote.Expired, quote.DraftRevisionNo, quote.LossReason), (item.Expired, item.DraftRevisionNo, item.LossReason));
            var held = quote.Revisions.LastOrDefault(r => r.SentAt is not null) ?? quote.Revisions[^1];
            Assert.Equal((held.No, held.QuoteDate, held.ValidUntil), (item.RevisionNo, item.QuoteDate, item.ValidUntil));
        }

        Assert.Equal(1, all.Items.Count(i => i is { Status: QuoteStatus.PartlyOrdered, Expired: true }));
        Assert.Equal(2, all.Items.Count(i => i.DraftRevisionNo == 2));
        foreach (var state in Enum.GetValues<QuoteListState>())
        {
            var shown = await ListAsync(admin, $"partyId={customer}&state={state}");
            var ids = expected.Where(e => QuoteListStates.StatusesOf(state).Contains(e.Value)).Select(e => e.Key).Order().ToList();
            Assert.True(ids.SequenceEqual(shown.Items.Select(i => i.Id).Order()), state.ToString());
            Assert.Equal(ids.Count, shown.Total);
        }

        var counts = (await admin.GetFromJsonAsync<List<QuoteStatusCount>>($"{Quotes}/counts?partyId={customer}", Ct))!;
        Assert.Equal(expected.GroupBy(e => e.Value).OrderBy(g => g.Key).Select(g => new QuoteStatusCount(g.Key, g.Count())), counts);
        Assert.Equal(Enum.GetValues<QuoteStatus>().Length, counts.Count);
        Assert.Empty((await admin.GetFromJsonAsync<List<QuoteStatusCount>>($"{Quotes}/counts?partyId={Guid.NewGuid()}", Ct))!);

        void Add(QuoteStatus status, QuoteDetail quote) => expected.Add(quote.Id, status);

        async Task<QuoteDetail> SentAsync(int days = 15)
        {
            var quote = await admin.CreateQuoteAsync(Form(customer, lines));
            await MarkSentAsync(factory, quote.Id, days);
            return await admin.QuoteAsync(quote.Id);
        }

        Task<QuoteDetail> OrderedAsync(QuoteDetail quote, params decimal[] quantities) => admin.OrderedAsync(quote, OrderForm(world, quote, quantities));

        Task<QuoteDetail> RevisedAsync(QuoteDetail quote) => admin.DoneAsync(quote, "revisions", quote.RowVersion);

        async Task<QuoteDetail> ClosedAsync(QuoteDetail quote, CloseQuoteRequest request) => await ReadAsync(await admin.CloseAsync(quote, request));
    }

    /// <summary>Whatever way a Turkish or an English keyboard writes it.</summary>
    [Theory]
    [InlineData("ışıklı")]
    [InlineData("IŞIKLI")]
    [InlineData("isikli")]
    [InlineData("İSIKLI gö")]
    [InlineData("isparta")]
    [InlineData("ISPARTA")]
    [InlineData("ıSPARTA  çelik")]
    public async Task The_text_is_found_whatever_the_letters_in_subject_and_customer(string typed)
    {
        var admin = await factory.SignedInAsAdministratorAsync();
        var mark = Guid.NewGuid().ToString("N")[..8];
        var party = (await admin.PostAsync<PartySummary>("/api/parties", new SavePartyRequest($"{mark} İsparta Çelik", PartyKind.Company, IsCustomer: true))).Id;
        var quote = await admin.CreateQuoteAsync(Form(party) with { Subject = "Işıklı göstergeler" });
        var plain = await admin.CreateQuoteAsync(Form(await admin.CreateCustomerAsync()) with { Subject = "50% x_y [a]" });

        Assert.Equal([quote.Id], await FoundAsync(typed));
        Assert.Equal([quote.Id], await FoundAsync(quote.Code.ToLowerInvariant()));
        // What is a pattern for the database is a text for the user.
        foreach (var (text, found) in new[] { ("0% X_", true), ("[a]", true), ("50_ x", false), ("[a-z]", false) })
        {
            Assert.Equal(found, (await ListAsync(admin, $"partyId={plain.PartyId}&q={Uri.EscapeDataString(text)}")).Total == 1);
        }

        Assert.Empty(await FoundAsync("\u200b"));

        async Task<List<Guid>> FoundAsync(string text) => [.. (await ListAsync(admin, $"partyId={party}&q={Uri.EscapeDataString(text)}")).Items.Select(i => i.Id)];
    }

    [Fact]
    public async Task The_amounts_stand_per_currency_and_are_those_of_the_revision_the_customer_holds()
    {
        var admin = await factory.SignedInAsAdministratorAsync();
        var (customer, unit) = (await admin.CreateCustomerAsync(), (await admin.CreateUnitAsync()).Id);
        var quote = await admin.SentAsync(await admin.CreateQuoteAsync(Form(
            customer,
            Text(unit, "Dolar", 3, 10.005m, "USD"),
            Text(unit, "Lira", 2, 90) with { Alternatives = [new(null, "Muadil", "EUR", 20, NetPrice: 1000)] },
            Text(unit, "Lira 10", 1, 0.05m) with { VatRate = 10 })));
        var revised = await admin.DoneAsync(quote, "revisions", quote.RowVersion);
        await admin.SavedDraftAsync(revised, Form(customer, Text(unit, "Yeni", 1, 1, "EUR")) with { Subject = "Yeni konu" });

        var item = Assert.Single((await ListAsync(admin, $"partyId={customer}")).Items);

        // 3 × 10,005 = 30,015 → 30,02; its VAT is 6,004 → 6,00. The lira are 180 + 36 and 0,05 + 0,01.
        Assert.Equal([new("TRY", 180.05m, 216.06m), new("USD", 30.02m, 36.02m)], item.Amounts);
        Assert.Equal((1, null, 2), (item.RevisionNo, item.Subject, item.DraftRevisionNo));
        Assert.Equal(QuoteMath.TotalsOf(quote.Current.Lines).Select(t => new QuoteAmount(t.Currency, t.Base, t.Grand)), item.Amounts);
        var empty = await admin.CreateCustomerAsync();
        await admin.CreateQuoteAsync(Form(empty, Text(unit, net: null)));
        Assert.Empty(Assert.Single((await ListAsync(admin, $"partyId={empty}")).Items).Amounts);
    }

    [Fact]
    public async Task The_pages_follow_each_other_the_newest_first_and_the_filters_narrow_them()
    {
        var admin = await factory.SignedInAsAdministratorAsync();
        var customer = await admin.CreateCustomerAsync();
        var (writer, other) = await factory.SignedInWithAsync(admin, "teklif.yazan", CrmPermissions.QuotesManage, CrmPermissions.QuotesView);
        var made = new List<QuoteDetail>();
        foreach (var (client, day) in new[] { (admin, -2), (admin, 0), (other, -1), (admin, 0), (admin, -2) })
        {
            made.Add(await client.CreateQuoteAsync(Form(customer) with { QuoteDate = Today.AddDays(day) }));
        }

        string[] ordered = [made[3].Code, made[1].Code, made[2].Code, made[4].Code, made[0].Code];
        var pages = new List<string>();
        foreach (var skip in new[] { 0, 2, 4 })
        {
            var page = await ListAsync(admin, $"partyId={customer}&skip={skip}&take=2");
            Assert.Equal(5, page.Total);
            pages.AddRange(page.Items.Select(i => i.Code));
        }

        Assert.Equal(ordered, pages);
        Assert.Equal(ordered[..3], await CodesAsync($"from={Today.AddDays(-1):yyyy-MM-dd}"));
        Assert.Equal(ordered[2..], await CodesAsync($"to={Today.AddDays(-1):yyyy-MM-dd}"));
        Assert.Equal([made[2].Code], await CodesAsync($"preparedBy={writer.Id}"));
        Assert.Contains(new QuotePreparer(writer.Id, writer.FullName), (await admin.GetFromJsonAsync<List<QuotePreparer>>($"{Quotes}/preparers", Ct))!);

        foreach (var (query, field) in new[] { ("state=bilinmeyen", "state"), ("from=1999-01-01", "from"), ("from=2027-02-02&to=2027-02-01", "to") })
        {
            using var refused = await admin.GetAsync($"{Quotes}?{query}", Ct);
            Assert.Equal(field, (await StockOperationTestData.FieldErrorAsync(refused)).Field);
            using var file = await admin.GetAsync($"{Export}?{query}", Ct);
            Assert.Equal(HttpStatusCode.BadRequest, file.StatusCode);
        }

        async Task<IEnumerable<string>> CodesAsync(string query) => (await ListAsync(admin, $"partyId={customer}&{query}")).Items.Select(i => i.Code);
    }

    /// <summary>Read as text, since SQL Server mostly happens to answer equal dates in that order without being asked.</summary>
    [Fact]
    public async Task The_pages_are_cut_by_the_date_and_then_the_number()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var rows = QuoteListRows.Of(scope.ServiceProvider.GetRequiredService<CrmDbContext>(), Guid.NewGuid(), new(), Today);

        Assert.Matches(@"ORDER BY \[\w+\]\.\[QuoteDate\] DESC, \[\w+\]\.\[Code\] DESC\s+OFFSET", QuoteListRows.Page(rows, 2, 2).Select(r => r.Quote.Id).ToQueryString());
    }

    [Fact]
    public async Task The_file_holds_the_rows_of_the_list_with_columns_per_currency_and_the_reason_of_a_loss()
    {
        var admin = await factory.SignedInAsAdministratorAsync();
        var (customer, unit) = (await admin.CreateCustomerAsync(), (await admin.CreateUnitAsync()).Id);
        var lost = await admin.SentAsync(await admin.CreateQuoteAsync(Form(customer, Text(unit), Text(unit, net: 10, currency: "EUR")) with { Subject = "Işıklı pano" }));
        await ReadAsync(await admin.CloseAsync(lost, new(QuoteCloseKind.Lost, QuoteLossReason.OutOfStock)));
        await admin.CreateQuoteAsync(Form(customer, Text(unit)) with { Subject = "Işıklı tabela" });

        foreach (var query in new[] { "q=isikli", "q=isikli&state=Lost", "state=Open", "q=yok" })
        {
            var shown = await ListAsync(admin, $"partyId={customer}&{query}");
            var file = await SheetAsync(admin, $"partyId={customer}&{query}");
            Assert.Equal(shown.Items.Select(i => i.Code), file.Skip(1).Select(r => r[0]));
        }

        var rows = await SheetAsync(admin, $"partyId={customer}&state=Lost");
        Assert.Equal(
            ["Teklif no", "Revizyon", "Tarih", "Müşteri", "Konu", "Geçerlilik", "Durum", "Süresi doldu", "Kayıp nedeni", "KDV matrahı (TL)", "Genel toplam (TL)",
             "KDV matrahı (USD)", "Genel toplam (USD)", "KDV matrahı (EUR)", "Genel toplam (EUR)", "Hazırlayan"],
            rows[0]);
        Assert.Equal(
            [lost.Code, "1", lost.PartyTitle, "Işıklı pano", "Kaybedildi", "Stok yok", "180", "216", "", "", "20", "24", lost.CreatedByName!],
            rows[1].Where((_, i) => i is not (2 or 5 or 7)));
    }

    [Fact]
    public async Task The_list_needs_the_view_and_the_file_its_own_permission_too()
    {
        var admin = await factory.SignedInAsAdministratorAsync();
        var (_, viewer) = await factory.SignedInWithAsync(admin, "teklif.goren", CrmPermissions.QuotesView);
        var (_, stranger) = await factory.SignedInWithAsync(admin, "teklif.gormeyen", CrmPermissions.QuotesExport, PartiesPermissions.PartiesView);

        foreach (var address in new[] { Quotes, $"{Quotes}/counts?partyId={Guid.NewGuid()}", $"{Quotes}/preparers" })
        {
            Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync(address, Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await stranger.GetAsync(address, Ct)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync(Export, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await stranger.GetAsync(Export, Ct)).StatusCode);
    }

    private static async Task<QuoteListPage> ListAsync(HttpClient client, string query) => (await client.GetFromJsonAsync<QuoteListPage>($"{Quotes}?{query}", Ct))!;

    private static async Task<List<string[]>> SheetAsync(HttpClient client, string query)
    {
        using var response = await client.GetAsync($"{Export}?{query}", Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return ExcelTestData.ReadSheet(await response.Content.ReadAsByteArrayAsync(Ct));
    }

    /// <summary>An order that was cut after its first step and takes all that is open of the main lines.</summary>
    private Task PendingAsync(StockWorld world, QuoteDetail quote)
    {
        var id = Guid.NewGuid();
        var lines = quote.Current.Lines.Where(l => l.OpenQuantity > 0).Select((l, i) => FormattableString.Invariant(
            $"INSERT crm.QuoteOrderLines (QuoteOrderId, [LineNo], LineId, ProductId, UnitId, Quantity, UnitPrice, Currency) VALUES ('{id}', {i + 1}, '{l.Id}', '{l.ProductId}', '{l.UnitId}', {l.OpenQuantity}, 5, 'TRY');"));
        return ReportingModuleTests.ScalarAsync(
            factory,
            $"""
             INSERT crm.QuoteOrders (Id, QuoteId, RevisionId, RequestHash, [State], BranchId, Priority, Note, CreatedAt)
             SELECT '{id}', QuoteId, Id, 0x00, 1, '{world.Branch.Id}', 1, N'Teklif', SYSUTCDATETIME() FROM crm.QuoteRevisions WHERE QuoteId = '{quote.Id}';
             {string.Concat(lines)} SELECT 1
             """);
    }
}

/// <summary>The list on the last valid day of a quote: the day turns at midnight in Istanbul, which is 21:00 of the server's clock.</summary>
public sealed class QuoteListDayTests(ClockApiFactory factory) : IClassFixture<ClockApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_sent_quote_is_over_in_row_filter_and_counts_when_the_day_ends_in_Istanbul()
    {
        var last = Today.AddDays(1);
        var midnight = new DateTimeOffset(last, new TimeOnly(21, 0), TimeSpan.Zero);
        // An hour for the start of the host and the quote; the clock runs on meanwhile.
        factory.Clock.Offset = midnight.AddHours(-1) - DateTimeOffset.UtcNow;
        using var admin = await factory.SignedInAsAdministratorAsync();
        var customer = await admin.CreateCustomerAsync();
        await admin.SentAsync(await admin.CreateQuoteAsync(Form(customer, Text((await admin.CreateUnitAsync()).Id)) with { ValidUntil = last }));

        factory.Clock.Offset = midnight.AddMinutes(-1) - DateTimeOffset.UtcNow;
        await StandsAtAsync(QuoteStatus.Sent, QuoteListState.Expired);
        factory.Clock.Offset = midnight.AddMinutes(1) - DateTimeOffset.UtcNow;
        await StandsAtAsync(QuoteStatus.Expired, QuoteListState.Sent);

        async Task StandsAtAsync(QuoteStatus status, QuoteListState not)
        {
            var row = Assert.Single((await ListAsync((QuoteListState)status)).Items);
            Assert.Equal((status, status == QuoteStatus.Expired), (row.Status, row.Expired));
            Assert.Equal(0, (await ListAsync(not)).Total);
            Assert.Equal([new QuoteStatusCount(status, 1)], (await admin.GetFromJsonAsync<List<QuoteStatusCount>>($"{Quotes}/counts?partyId={customer}", Ct))!);
        }

        async Task<QuoteListPage> ListAsync(QuoteListState state) => (await admin.GetFromJsonAsync<QuoteListPage>($"{Quotes}?partyId={customer}&state={state}", Ct))!;
    }
}

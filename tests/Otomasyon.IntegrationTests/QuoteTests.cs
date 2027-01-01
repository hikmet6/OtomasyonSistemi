using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using static Otomasyon.IntegrationTests.QuoteTestData;

namespace Otomasyon.IntegrationTests;

/// <summary>Writing and reading the draft of a quote.</summary>
public sealed class QuoteTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_quote_is_read_back_as_it_was_written()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var party = await admin.CreatePartyAsync(isSupplier: false);
        var person = await admin.CreateContactAsync(party.Id);
        var setup = await admin.CreateSetupAsync() with { Unit = await admin.CreateMetreAsync() };
        var (card, other) = (await admin.CreateProductAsync(setup.ProductRequest("6205")), await admin.CreateProductAsync(setup.ProductRequest("6206")));
        var form = Form(
            party.Id,
            new SaveQuoteLine(card.Id, "Rulman 6205, 25x52x15", 3.5m, setup.Unit.Id, "USD", 20, 10.5m, 33.33m, 7.0004m, "Stoktan", "SAHTE", "SAHTE",
                [new(other.Id, "Bir boy büyüğü", "EUR", 10, NetPrice: 9), new(null, "Serbest", "TRY", 0, NetPrice: 1, Code: "X-1", BrandName: "ABC")]),
            Text(setup.Unit.Id)) with
        {
            ContactId = person.Id,
            Subject = "Yıllık bakım",
            PaymentTerms = "30 gün",
            DeliveryTerms = "Fabrika",
            Notes = "Not",
            InternalNote = "İç",
            ShowDiscount = true,
            InfoRateUsd = 41.234567m,
            InfoRateEur = 48m,
        };

        var made = await admin.CreateQuoteAsync(form);
        var read = await admin.QuoteAsync(made.Id);

        Assert.Matches("^TK-[0-9]{6}$", read.Code);
        Assert.Equal((party.Id, party.Title, QuoteStatus.Draft, false, null, true), (read.PartyId, read.PartyTitle, read.Status, read.Expired, read.DraftRevisionNo, read.CanChangeParty));
        Assert.NotNull(read.CreatedByName);
        var current = read.Current;
        Assert.Equal((1, form.QuoteDate, form.ValidUntil, person.Id, "Ali Veli"), (current.No, current.QuoteDate, current.ValidUntil, current.ContactId, current.ContactName));
        Assert.Equal(
            ("Yıllık bakım", "30 gün", "Fabrika", "Not", "İç", true, 41.234567m, 48m),
            (current.Subject, current.PaymentTerms, current.DeliveryTerms, current.Notes, current.InternalNote, current.ShowDiscount, current.InfoRateUsd, current.InfoRateEur));

        Assert.Equal(2, current.Lines.Count);
        var line = current.Lines[0];
        // The code and the brand are the card's, whatever the form said; the text is the user's.
        Assert.Equal((card.Id, card.InternalCode, setup.Brand.Name, setup.Unit.Name), (line.ProductId, line.Code, line.BrandName, line.UnitName));
        Assert.Equal(("Rulman 6205, 25x52x15", 3.5m, 10.5m, 33.33m, 7.0004m, "USD", 20m, "Stoktan"),
            (line.Description, line.Quantity, line.ListPrice, line.DiscountPercent, line.NetPrice, line.Currency, line.VatRate, line.DeliveryNote));
        Assert.Equal([other.Id, null], line.Alternatives.Select(a => a.ProductId));
        Assert.All(line.Alternatives, a => Assert.Equal((3.5m, setup.Unit.Id, setup.Unit.Name), (a.Quantity, a.UnitId, a.UnitName)));
        Assert.Equal(("X-1", "ABC", "TRY"), (line.Alternatives[1].Code, line.Alternatives[1].BrandName, line.Alternatives[1].Currency));
        Assert.Equal(("Özel imalat burç", null, null), (current.Lines[1].Description, current.Lines[1].ProductId, current.Lines[1].Code));
        Assert.Equal([("USD", 24.50m), ("TRY", 180m)], QuoteMath.TotalsOf(current.Lines).Select(t => (t.Currency, t.Base)).OrderByDescending(t => t.Currency));

        Assert.Equal(new QuoteRevisionHead(1, form.QuoteDate, form.ValidUntil, null, null), Assert.Single(read.Revisions));
        var created = Assert.Single(read.Events);
        Assert.Equal((QuoteEventKind.Created, 1, read.CreatedByName), (created.Kind, created.RevisionNo, created.ByName));
        var revision = await admin.GetFromJsonAsync<QuoteRevisionInfo>($"{Quotes}/{made.Id}/revisions/1", Ct);
        Assert.Equivalent(current, revision, strict: true);
        using var none = await admin.GetAsync($"{Quotes}/{made.Id}/revisions/2", Ct);
        Assert.Equal(HttpStatusCode.NotFound, none.StatusCode);
    }

    [Fact]
    public async Task The_same_key_answers_the_same_quote_and_refuses_another_form()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var unit = (await admin.CreateUnitAsync()).Id;
        var form = Form(await admin.CreateCustomerAsync(), Text(unit));

        var answers = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => admin.PostAsJsonAsync(Quotes, form, Ct)));
        var bodies = await Task.WhenAll(answers.Select(a => a.Content.ReadFromJsonAsync<QuoteDetail>(Ct)));
        using var other = await admin.PostAsJsonAsync(Quotes, form with { Lines = [Text(unit, net: 91)] }, Ct);
        using var keyless = await admin.PostAsJsonAsync(Quotes, form with { IdempotencyKey = null }, Ct);

        Assert.Equal((1, 5), (answers.Count(a => a.StatusCode == HttpStatusCode.Created), answers.Count(a => a.StatusCode == HttpStatusCode.OK)));
        Assert.Single(bodies.Select(b => (b!.Id, b.Code)).Distinct());
        Assert.Equal(HttpStatusCode.Conflict, other.StatusCode);
        Assert.Equal("idempotencyKey", (await StockOperationTestData.ProblemAsync(other)).GetProperty("field").GetString());
        Assert.Equal("idempotencyKey", (await StockOperationTestData.FieldErrorAsync(keyless)).Field);
        var stands = await admin.QuoteAsync(bodies[0]!.Id);
        Assert.Equal((90m, 1), (Assert.Single(stands.Current.Lines).NetPrice, stands.Events.Count));
    }

    [Fact]
    public async Task Of_different_forms_sent_at_once_with_one_key_one_is_written_and_the_others_refused()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var unit = (await admin.CreateUnitAsync()).Id;
        var form = Form(await admin.CreateCustomerAsync(), Text(unit));

        var answers = await Task.WhenAll(Enumerable.Range(1, 6).Select(n => admin.PostAsJsonAsync(Quotes, form with { Lines = [Text(unit, net: n)] }, Ct)));

        var won = Assert.Single(answers, a => a.StatusCode == HttpStatusCode.Created);
        foreach (var lost in answers.Where(a => a != won))
        {
            Assert.Equal(HttpStatusCode.Conflict, lost.StatusCode);
            Assert.Equal("idempotencyKey", (await StockOperationTestData.ProblemAsync(lost)).GetProperty("field").GetString());
        }

        var made = (await won.Content.ReadFromJsonAsync<QuoteDetail>(Ct))!;
        Assert.Equal(made.Current.Lines[0].NetPrice, Assert.Single((await admin.QuoteAsync(made.Id)).Current.Lines).NetPrice);
        Assert.Equal(1, await ReportingModuleTests.ScalarAsync(factory, $"SELECT COUNT(*) FROM crm.Quotes WHERE PartyId = '{form.PartyId}'"));
    }

    /// <summary>The first form may have been edited since: its key still answers the quote it made, as it is by now.</summary>
    [Fact]
    public async Task A_form_sent_again_after_an_edit_answers_the_quote_as_it_is()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var unit = (await admin.CreateUnitAsync()).Id;
        var form = Form(await admin.CreateCustomerAsync(), Text(unit));
        var made = await admin.CreateQuoteAsync(form);
        await admin.SavedDraftAsync(made, form with { Lines = [Text(unit, net: 50)] });

        using var again = await admin.PostAsJsonAsync(Quotes, form, Ct);

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(50m, (await again.Content.ReadFromJsonAsync<QuoteDetail>(Ct))!.Current.Lines[0].NetPrice);
    }

    [Fact]
    public async Task A_save_replaces_the_draft_and_moves_its_version_even_when_nothing_changed()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var unit = (await admin.CreateUnitAsync()).Id;
        var form = Form(await admin.CreateCustomerAsync(), Text(unit, "Bir") with { Alternatives = [new(null, "Başka", "TRY", 20)] }, Text(unit, "İki"));
        var made = await admin.CreateQuoteAsync(form);

        var same = await admin.SavedDraftAsync(made, form);
        var changed = await admin.SavedDraftAsync(same, form with { Subject = "Yeni", Lines = [Text(unit, "İki"), Text(unit, "Üç", net: null)] });
        var emptied = await admin.SavedDraftAsync(changed, form with { Lines = [] });

        Assert.NotEqual(made.Current.RowVersion, same.Current.RowVersion);
        Assert.Equal(["Bir", "İki"], same.Current.Lines.Select(l => l.Description));
        Assert.Equal("Başka", Assert.Single(same.Current.Lines[0].Alternatives).Description);
        Assert.Equal("Yeni", changed.Current.Subject);
        Assert.Equal([("İki", 90m), ("Üç", null)], changed.Current.Lines.Select(l => (l.Description, l.NetPrice)));
        Assert.Empty(emptied.Current.Lines);
        Assert.Equal((made.Code, 1), (emptied.Code, emptied.Revisions.Count));
        Assert.Equal(0, await ReportingModuleTests.ScalarAsync(
            factory, $"SELECT COUNT(*) FROM crm.QuoteLines l JOIN crm.QuoteRevisions r ON r.Id = l.RevisionId WHERE r.QuoteId = '{made.Id}'"));
    }

    [Fact]
    public async Task Of_two_drafts_saved_at_once_one_is_written_whole_and_the_other_refused()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var unit = (await admin.CreateUnitAsync()).Id;
        var form = Form(await admin.CreateCustomerAsync(), Text(unit));
        var made = await admin.CreateQuoteAsync(form);

        var answers = await Task.WhenAll(Enumerable.Range(1, 8).Select(n =>
            admin.SaveDraftAsync(made, form with { Subject = $"Konu {n}", Lines = [.. Enumerable.Range(1, n).Select(_ => Text(unit, $"Satır {n}"))] })));

        var won = Assert.Single(answers, a => a.StatusCode == HttpStatusCode.OK);
        foreach (var lost in answers.Where(a => a != won))
        {
            Assert.Equal(HttpStatusCode.Conflict, lost.StatusCode);
            Assert.Contains("son halini okuyun", System.Text.Json.JsonDocument.Parse(await lost.Content.ReadAsStringAsync(Ct)).RootElement.GetProperty("detail").GetString()!, StringComparison.Ordinal);
        }

        var stands = (await admin.QuoteAsync(made.Id)).Current;
        Assert.Equal((await won.Content.ReadFromJsonAsync<QuoteDetail>(Ct))!.Current.Subject, stands.Subject);
        Assert.Equal(int.Parse(stands.Subject![5..], System.Globalization.CultureInfo.InvariantCulture), stands.Lines.Count);
        Assert.All(stands.Lines, l => Assert.Equal(stands.Subject.Replace("Konu", "Satır", StringComparison.Ordinal), l.Description));
    }

    /// <summary>Read in pieces, the customer of before could come with the version of after, and the next save would bring the old one back.</summary>
    [Fact]
    public async Task A_quote_read_while_it_is_saved_is_of_one_moment()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var unit = (await admin.CreateUnitAsync()).Id;
        Guid[] parties = [await admin.CreateCustomerAsync(), await admin.CreateCustomerAsync()];
        SaveQuoteRequest FormOf(Guid party) => Form(party, Text(unit, party.ToString())) with { Subject = party.ToString() };
        var quote = await admin.CreateQuoteAsync(FormOf(parties[0]));

        var done = false;
        async Task<List<QuoteDetail>> ReadAsync()
        {
            List<QuoteDetail> read = [];
            while (!Volatile.Read(ref done))
            {
                read.Add(await admin.QuoteAsync(quote.Id));
            }

            return read;
        }

        var readers = Enumerable.Range(0, 4).Select(_ => ReadAsync()).ToList();
        try
        {
            for (var i = 1; i <= 60; i++)
            {
                quote = await admin.SavedDraftAsync(quote, FormOf(parties[i % 2]));
            }
        }
        finally
        {
            Volatile.Write(ref done, true);
        }

        var all = (await Task.WhenAll(readers)).SelectMany(r => r).ToList();
        Assert.NotEmpty(all);
        Assert.All(all, q => Assert.Equal((q.PartyId.ToString(), q.PartyId.ToString()), (q.Current.Subject, Assert.Single(q.Current.Lines).Description)));
    }

    [Fact]
    public async Task Cards_and_units_that_will_not_do_are_refused_at_their_line()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var party = await admin.CreateCustomerAsync();
        var setup = await admin.CreateSetupAsync();
        var box = (await admin.CreateUnitAsync()).Id;
        var (boxed, plain) = (await admin.CreateBoxedProductAsync(setup, box, "6205"), await admin.CreateProductAsync(setup.ProductRequest("6206")));
        SaveQuoteLine Card(Guid card, Guid unit, params SaveQuoteAlternative[] others) => new(card, "Kart", 1, unit, "TRY", 20, NetPrice: 1, Alternatives: others);
        SaveQuoteAlternative Other(Guid card) => new(card, "Başka", "TRY", 20, NetPrice: 1);
        var good = Text(setup.Unit.Id);

        async Task RefusedAsync(string field, params SaveQuoteLine[] lines)
        {
            using var response = await admin.PostAsJsonAsync(Quotes, Form(party, lines), Ct);
            Assert.Equal(field, (await StockOperationTestData.FieldErrorAsync(response)).Field);
        }

        await RefusedAsync("lines[1].productId", good, Card(Guid.NewGuid(), setup.Unit.Id));
        await RefusedAsync("lines[1].unitId", good, Card(plain.Id, box));
        await RefusedAsync("lines[0].unitId", Card(boxed.Id, Guid.NewGuid()));
        await RefusedAsync("lines[0].unitId", Text(Guid.NewGuid()));
        await RefusedAsync("lines[0].unitId", Text(Guid.Empty));
        await RefusedAsync("lines[1].alternatives[1].productId", good, Card(boxed.Id, box, Other(boxed.Id), Other(plain.Id)));
        await RefusedAsync("lines[0].alternatives[0].productId", Card(boxed.Id, box, Other(Guid.NewGuid())));
        await RefusedAsync("lines[0].alternatives[0].productId", Text(box) with { Alternatives = [Other(plain.Id)] });

        var made = await admin.CreateQuoteAsync(Form(party, Card(boxed.Id, box, Other(boxed.Id)), Card(boxed.Id, setup.Unit.Id, Other(plain.Id))));
        Assert.Equal(new[] { box, setup.Unit.Id }, made.Current.Lines.Select(l => l.UnitId));
    }

    /// <summary>The rule of an order: what counts is the quantity in the card's base unit, for each card of the group.</summary>
    [Fact]
    public async Task A_quantity_must_suit_the_base_unit_of_every_card()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var party = await admin.CreateCustomerAsync();
        var setup = await admin.CreateSetupAsync();
        var (box, metre) = ((await admin.CreateUnitAsync()).Id, await admin.CreateMetreAsync());
        var ten = (await admin.CreateBoxedProductAsync(setup, box, "6205")).Id;
        var five = (await admin.CreateProductAsync(setup.ProductRequest("6206") with { Units = [new ProductUnit(box, 5)] })).Id;
        var belt = (await admin.CreateProductAsync((setup with { Unit = metre }).ProductRequest("6207") with { Units = [new ProductUnit(box, 0.3333m)] })).Id;
        SaveQuoteLine Card(Guid card, decimal quantity, Guid unit, params SaveQuoteAlternative[] others) =>
            new(card, "Kart", quantity, unit, "TRY", 20, NetPrice: 1, Alternatives: others);
        SaveQuoteAlternative Other(Guid? card) => new(card, "Başka", "TRY", 20, NetPrice: 1);

        async Task RefusedAsync(string field, string message, SaveQuoteLine line)
        {
            using var response = await admin.PostAsJsonAsync(Quotes, Form(party, Text(box), line), Ct);
            var error = await StockOperationTestData.FieldErrorAsync(response);
            Assert.Equal(field, error.Field);
            Assert.EndsWith(message, error.Message, StringComparison.Ordinal);
        }

        await RefusedAsync("lines[1].quantity", StockQuantityRules.WholeMessage, Card(ten, 1.5m, setup.Unit.Id));
        await RefusedAsync("lines[1].quantity", StockQuantityRules.WholeMessage, Card(ten, 0.25m, box));
        await RefusedAsync("lines[1].quantity", StockQuantityRules.ConversionMessage, Card(belt, 1.5m, box));
        await RefusedAsync("lines[1].quantity", "Miktar çok büyük.", Card(ten, 999_999_999, box));
        await RefusedAsync("lines[1].alternatives[1].productId", StockQuantityRules.WholeMessage, Card(ten, 0.5m, box, Other(ten), Other(five)));
        await RefusedAsync("lines[1].alternatives[0].productId", StockQuantityRules.WholeMessage, Text(box, quantity: 0.5m) with { Alternatives = [Other(five)] });

        var made = await admin.CreateQuoteAsync(Form(
            party, Card(ten, 0.5m, box, Other(ten), Other(null)), Card(belt, 1.234m, metre.Id), Text(setup.Unit.Id, quantity: 1.5m)));
        Assert.Equal([0.5m, 1.234m, 1.5m], made.Current.Lines.Select(l => l.Quantity));
    }

    /// <summary>The line then says what the totals say.</summary>
    [Fact]
    public async Task An_empty_percent_beside_a_list_price_is_stored_as_the_percent_of_the_two()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var unit = (await admin.CreateUnitAsync()).Id;
        SaveQuoteLine Priced(decimal? list, decimal? net) => Text(unit, net: net) with { ListPrice = list };

        var made = await admin.CreateQuoteAsync(Form(
            await admin.CreateCustomerAsync(),
            Priced(100, 100) with { Alternatives = [new(null, "Başka", "TRY", 20, ListPrice: 50, NetPrice: 50)] },
            Priced(100, null),
            Priced(null, 100)));

        Assert.Equal([0m, null, null], made.Current.Lines.Select(l => l.DiscountPercent));
        Assert.Equal(0m, Assert.Single(made.Current.Lines[0].Alternatives).DiscountPercent);
    }

    [Fact]
    public async Task A_passive_card_is_taken_and_marked()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var request = setup.ProductRequest("6205");
        var card = await admin.CreateProductAsync(request);
        using var passive = await admin.PutAsJsonAsync($"/api/products/{card.Id}", request with { IsActive = false }, Ct);
        passive.EnsureSuccessStatusCode();

        var made = await admin.CreateQuoteAsync(Form(await admin.CreateCustomerAsync(), new SaveQuoteLine(card.Id, "Eski", 1, setup.Unit.Id, "TRY", 20), Text(setup.Unit.Id)));

        Assert.Equal([true, false], made.Current.Lines.Select(l => l.CardIsPassive));
        Assert.Equal(card.InternalCode, made.Current.Lines[0].Code);
    }

    /// <summary>What does not fit is a refusal at its field and never a failure of the server; the largest that fits is written.</summary>
    [Fact]
    public async Task Numbers_and_lines_beyond_their_limits_are_refused_at_the_field()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (party, unit) = (await admin.CreateCustomerAsync(), (await admin.CreateUnitAsync()).Id);
        async Task RefusedAsync(string field, SaveQuoteRequest form)
        {
            using var response = await admin.PostAsJsonAsync(Quotes, form, Ct);
            Assert.Equal(field, (await StockOperationTestData.FieldErrorAsync(response)).Field);
        }

        await RefusedAsync("lines[0].quantity", Form(party, Text(unit, quantity: decimal.MaxValue)));
        await RefusedAsync("lines[0].quantity", Form(party, Text(unit, quantity: 1.0001m)));
        await RefusedAsync("lines[0].netPrice", Form(party, Text(unit, net: decimal.MaxValue)));
        await RefusedAsync("lines[0].netPrice", Form(party, Text(unit, quantity: QuoteMath.MaxQuantity, net: QuoteMath.MaxPrice)));
        await RefusedAsync("lines[0].alternatives[0].discountPercent",
            Form(party, Text(unit) with { Alternatives = [new(null, "Başka", "TRY", 20, 100, 10, 80)] }));
        await RefusedAsync("infoRateUsd", Form(party, Text(unit)) with { InfoRateUsd = decimal.MaxValue });

        // The save of a draft keeps the same limits.
        var form = Form(party, Text(unit));
        var draft = await admin.CreateQuoteAsync(form);
        using var tooMuch = await admin.SaveDraftAsync(draft, form with { Lines = [Text(unit, quantity: decimal.MaxValue)] });
        Assert.Equal("lines[0].quantity", (await StockOperationTestData.FieldErrorAsync(tooMuch)).Field);

        await RefusedAsync("lines", Form(party, [.. Enumerable.Repeat(Text(unit), QuoteLimits.Lines), Text(unit)]));
        await RefusedAsync("lines", Form(party, [.. Enumerable.Repeat(Text(unit), QuoteLimits.Lines - 1), Text(unit) with { Alternatives = [new(null, "Başka", "TRY", 20)] }]));

        var most = await admin.CreateQuoteAsync(Form(
            party, [.. Enumerable.Repeat(Text(unit, new string('ğ', QuoteLimits.Description), 9_999_999.999m, 4_000_000.9999m, "EUR"), QuoteLimits.Lines)]) with
        {
            InfoRateEur = QuoteMath.MaxRate,
        });
        Assert.Equal((QuoteLimits.Lines, 9_999_999.999m, 4_000_000.9999m), (most.Current.Lines.Count, most.Current.Lines[^1].Quantity, most.Current.Lines[^1].NetPrice));
    }

    /// <summary>Who may be given a quote: an active customer or candidate, on a new quote and when the customer of a draft changes.</summary>
    [Fact]
    public async Task Only_an_active_customer_or_candidate_is_taken()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var unit = (await admin.CreateUnitAsync()).Id;
        var supplier = (await admin.CreatePartyAsync(isSupplier: true)).Id;
        async Task<Guid> PartyAsync(bool customer = false, bool candidate = false, bool supplies = false, bool active = true) => (await admin.PostAsync<PartySummary>(
            "/api/parties",
            new SavePartyRequest(CatalogTestData.NewName("Cari"), PartyKind.Company, IsCustomer: customer, IsSupplier: supplies, IsActive: active, IsCandidate: candidate))).Id;
        var (candidate, supplyingCandidate) = (await PartyAsync(candidate: true), await PartyAsync(candidate: true, supplies: true));
        var form = Form(await admin.CreateCustomerAsync(), Text(unit));
        var draft = await admin.CreateQuoteAsync(form);

        foreach (var (party, message) in new[]
        {
            (Guid.Empty, "Cari bulunamadı."), (Guid.NewGuid(), "Cari bulunamadı."),
            (supplier, "Teklif yalnız müşteriye ya da aday müşteriye verilir; başka bir cari seçin."),
            (await PartyAsync(customer: true, active: false), "Pasif bir cari seçilemez."),
            (await PartyAsync(candidate: true, active: false), "Pasif bir cari seçilemez."),
        })
        {
            using var created = await admin.PostAsJsonAsync(Quotes, Form(party, Text(unit)), Ct);
            using var moved = await admin.SaveDraftAsync(draft, form with { PartyId = party });
            Assert.Equal(("partyId", message), await StockOperationTestData.FieldErrorAsync(created));
            Assert.Equal(("partyId", message), await StockOperationTestData.FieldErrorAsync(moved));
        }

        Assert.Equal(supplyingCandidate, (await admin.CreateQuoteAsync(Form(supplyingCandidate, Text(unit)))).PartyId);
        Assert.Equal(candidate, (await admin.SavedDraftAsync(draft, form with { PartyId = candidate })).PartyId);
    }

    [Fact]
    public async Task The_customer_may_change_until_a_revision_is_sent_and_the_person_must_be_of_that_customer()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var unit = (await admin.CreateUnitAsync()).Id;
        var (first, second) = (await admin.CreateCustomerAsync(), await admin.CreatePartyAsync(isSupplier: false));
        var (person, stranger) = (await admin.CreateContactAsync(first), await admin.CreateContactAsync(second.Id, CrmTestData.Person("Zeynep")));
        var form = Form(first, Text(unit)) with { ContactId = person.Id };

        using var foreign = await admin.PostAsJsonAsync(Quotes, form with { ContactId = stranger.Id }, Ct);
        Assert.Equal("contactId", (await StockOperationTestData.FieldErrorAsync(foreign)).Field);
        var made = await admin.CreateQuoteAsync(form);
        using var left = await admin.SaveDraftAsync(made, form with { PartyId = second.Id });
        Assert.Equal("contactId", (await StockOperationTestData.FieldErrorAsync(left)).Field);
        using var supplier = await admin.SaveDraftAsync(made, form with { PartyId = (await admin.CreatePartyAsync(isSupplier: true)).Id });
        Assert.Equal("partyId", (await StockOperationTestData.FieldErrorAsync(supplier)).Field);

        // The name written then stays; what was refused above wrote nothing.
        using var renamed = await admin.PutAsJsonAsync($"{CrmTestData.Contacts(first)}/{person.Id}", new SaveContactRequest("Ali Yeni"), Ct);
        renamed.EnsureSuccessStatusCode();
        var kept = await admin.SavedDraftAsync(made, form);
        Assert.Equal((first, "Ali Veli"), (kept.PartyId, kept.Current.ContactName));
        var moved = await admin.SavedDraftAsync(kept, form with { PartyId = second.Id, ContactId = stranger.Id });
        Assert.Equal((second.Id, second.Title, "Zeynep"), (moved.PartyId, moved.PartyTitle, moved.Current.ContactName));

        // A first revision that was sent, and a draft beside it.
        await MarkSentAsync(factory, made.Id);
        await ReportingModuleTests.ScalarAsync(factory,
            $"INSERT crm.QuoteRevisions (Id, QuoteId, No, QuoteDate, ValidUntil, ShowDiscount, CreatedAt) SELECT NEWID(), Id, 2, '{Today:yyyy-MM-dd}', '{Today:yyyy-MM-dd}', 0, SYSUTCDATETIME() FROM crm.Quotes WHERE Id = '{made.Id}'; SELECT 1");
        var revised = await admin.QuoteAsync(made.Id);
        Assert.Equal((QuoteStatus.Sent, 2, false, 2), (revised.Status, revised.DraftRevisionNo, revised.CanChangeParty, revised.Current.No));
        using var late = await admin.SaveDraftAsync(revised, form with { ContactId = null });
        Assert.Equal("partyId", (await StockOperationTestData.FieldErrorAsync(late)).Field);
        var saved = await admin.SavedDraftAsync(revised, form with { PartyId = second.Id, ContactId = null });
        Assert.Equal((2, 1), (saved.Current.No, saved.Current.Lines.Count));
        Assert.Single((await admin.GetFromJsonAsync<QuoteRevisionInfo>($"{Quotes}/{made.Id}/revisions/1", Ct))!.Lines);
    }

    /// <summary>A customer made passive after the quote was written does not lock its draft.</summary>
    [Fact]
    public async Task A_customer_made_passive_since_keeps_the_draft()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var party = await admin.CreatePartyAsync(isSupplier: false);
        var form = Form(party.Id, Text((await admin.CreateUnitAsync()).Id));
        var made = await admin.CreateQuoteAsync(form);
        using var passive = await admin.PutAsJsonAsync($"/api/parties/{party.Id}", new SavePartyRequest("Yeni Unvan", PartyKind.Company, IsCustomer: true, IsActive: false), Ct);
        passive.EnsureSuccessStatusCode();

        Assert.Equal("Yeni Unvan", (await admin.SavedDraftAsync(made, form)).PartyTitle);
    }

    [Fact]
    public async Task What_was_sent_or_closed_is_not_saved_again()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var form = Form(await admin.CreateCustomerAsync(), Text((await admin.CreateUnitAsync()).Id));
        var (sent, closed) = (await admin.CreateQuoteAsync(form), await admin.CreateQuoteAsync(form with { IdempotencyKey = StockOperationTestData.NewKey() }));
        await MarkSentAsync(factory, sent.Id, validDays: -1);
        await ReportingModuleTests.ScalarAsync(factory, $"UPDATE crm.Quotes SET CloseKind = 1 WHERE Id = '{closed.Id}'; SELECT 1");

        var expired = await admin.QuoteAsync(sent.Id);
        var lost = await admin.QuoteAsync(closed.Id);
        using var toSent = await admin.SaveDraftAsync(expired, form with { Lines = [] });
        using var toClosed = await admin.SaveDraftAsync(lost, form with { Lines = [] });

        Assert.Equal((QuoteStatus.Expired, true, null), (expired.Status, expired.Expired, expired.DraftRevisionNo));
        Assert.Equal((QuoteStatus.Lost, false), (lost.Status, lost.CanChangeParty));
        Assert.Equal((HttpStatusCode.Conflict, HttpStatusCode.Conflict), (toSent.StatusCode, toClosed.StatusCode));
        Assert.Single((await admin.QuoteAsync(sent.Id)).Current.Lines);
        Assert.Single((await admin.QuoteAsync(closed.Id)).Current.Lines);
    }

    [Fact]
    public async Task A_quote_of_another_company_is_not_there()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var form = Form(await admin.CreateCustomerAsync(), Text((await admin.CreateUnitAsync()).Id));
        var made = await admin.CreateQuoteAsync(form);
        await ReportingModuleTests.ScalarAsync(factory, $"UPDATE crm.Quotes SET CompanyId = NEWID() WHERE Id = '{made.Id}'; SELECT 1");

        using var read = await admin.GetAsync($"{Quotes}/{made.Id}", Ct);
        using var revision = await admin.GetAsync($"{Quotes}/{made.Id}/revisions/1", Ct);
        using var saved = await admin.SaveDraftAsync(made, form);
        using var unknown = await admin.PutAsJsonAsync(Draft(Guid.NewGuid()), form, Ct);

        Assert.All([read, revision, saved, unknown], r => Assert.Equal(HttpStatusCode.NotFound, r.StatusCode));
    }

    [Fact]
    public async Task Each_call_needs_its_own_permission_and_a_person_the_right_to_see_persons()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var party = await admin.CreateCustomerAsync();
        var person = await admin.CreateContactAsync(party);
        var form = Form(party, Text((await admin.CreateUnitAsync()).Id)) with { ContactId = person.Id };
        var made = await admin.CreateQuoteAsync(form);
        using var viewer = await SignedInAsync(admin, CrmPermissions.QuotesView);
        using var writer = await SignedInAsync(admin, CrmPermissions.QuotesManage);

        Assert.Equal(made.Code, (await viewer.QuoteAsync(made.Id)).Code);
        using var create = await viewer.PostAsJsonAsync(Quotes, form, Ct);
        using var save = await viewer.SaveDraftAsync(made, form);
        using var defaults = await viewer.GetAsync($"{Quotes}/defaults", Ct);
        using var read = await writer.GetAsync($"{Quotes}/{made.Id}", Ct);
        using var revision = await writer.GetAsync($"{Quotes}/{made.Id}/revisions/1", Ct);
        Assert.All([create, save, defaults, read, revision], r => Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode));

        using var chosen = await writer.PostAsJsonAsync(Quotes, form with { IdempotencyKey = StockOperationTestData.NewKey() }, Ct);
        Assert.Equal("contactId", (await StockOperationTestData.FieldErrorAsync(chosen)).Field);
        Assert.Equal("Ali Veli", (await writer.SavedDraftAsync(made, form)).Current.ContactName);
    }

    /// <summary>The name belongs to the quote. Who may not see the persons has no list to choose from, so their empty choice removes nobody.</summary>
    [Fact]
    public async Task A_save_by_who_may_not_see_the_persons_keeps_the_person_of_the_same_customer()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (party, other) = (await admin.CreateCustomerAsync(), await admin.CreateCustomerAsync());
        var person = await admin.CreateContactAsync(party);
        var form = Form(party, Text((await admin.CreateUnitAsync()).Id)) with { ContactId = person.Id };
        var made = await admin.CreateQuoteAsync(form);
        using var writer = await SignedInAsync(admin, CrmPermissions.QuotesView, CrmPermissions.QuotesManage);

        Assert.Equal("Ali Veli", (await writer.QuoteAsync(made.Id)).Current.ContactName);
        var kept = await writer.SavedDraftAsync(made, form with { ContactId = null, Subject = "Yeni" });
        Assert.Equal((person.Id, "Ali Veli", "Yeni"), (kept.Current.ContactId, kept.Current.ContactName, kept.Current.Subject));

        var removed = await admin.SavedDraftAsync(kept, form with { ContactId = null });
        Assert.Equal((null, null), (removed.Current.ContactId, removed.Current.ContactName));

        var again = await admin.SavedDraftAsync(removed, form);
        var moved = await writer.SavedDraftAsync(again, form with { PartyId = other, ContactId = null });
        Assert.Equal((other, null, null), (moved.PartyId, moved.Current.ContactId, moved.Current.ContactName));
    }

    [Fact]
    public async Task A_new_quote_starts_with_fifteen_days_and_twenty_percent()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        Assert.Equal(new QuoteDefaults(15, 20m, null, null), await admin.GetFromJsonAsync<QuoteDefaults>($"{Quotes}/defaults", Ct));
    }

    [Theory]
    [InlineData(CrmPermissions.QuotesView, "Görüntüle")]
    [InlineData(CrmPermissions.QuotesManage, "Yönet")]
    public async Task Each_permission_reaches_the_branch_manager_sales_and_the_administrator(string key, string action)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var definition = Assert.Single(factory.Services.GetServices<PermissionDefinition>(), d => d.Key == key);
        var roles = (await admin.GetFromJsonAsync<List<RoleSummary>>("/api/roles", Ct))!;

        Assert.Equal(("CRM", "Teklifler", action), (definition.Module, definition.Feature, definition.Action));
        string[] expected = [StartingRoles.Administrator, StartingRoles.BranchManager, StartingRoles.Sales];
        Assert.Equal(
            expected.Order(StringComparer.Ordinal),
            roles.Where(r => r.Permissions.Any(g => g.Key == key && g.Channels == Channels.All)).Select(r => r.Name).Order(StringComparer.Ordinal));
    }

    private async Task<HttpClient> SignedInAsync(HttpClient admin, params string[] permissions) =>
        (await factory.SignedInWithAsync(admin, "teklif." + Guid.NewGuid().ToString("N")[..8], permissions)).Client;
}

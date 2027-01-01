using System.Net;
using System.Net.Http.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Crm.Persistence;
using Otomasyon.Modules.Crm.Quotes;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.SharedKernel;
using static Otomasyon.IntegrationTests.QuoteTestData;

namespace Otomasyon.IntegrationTests;

/// <summary>Sending, revising, closing and reopening a quote (CRM-05).</summary>
public sealed class QuoteActionTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const string Send = "send";
    private const string Revise = "revisions";
    private const string Close = "close";
    private const string Reopen = "reopen";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_sent_revision_is_locked_and_written_into_the_history()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (made, form) = await DraftAsync(admin);

        var sent = await admin.SentAsync(made);

        Assert.Equal((QuoteStatus.Sent, false, null, false), (sent.Status, sent.Expired, sent.DraftRevisionNo, sent.CanChangeParty));
        Assert.NotNull(sent.Current.SentAt);
        Assert.Equal((made.CreatedByName, sent.Current.SentAt), (sent.Current.SentByName, sent.Revisions[0].SentAt));
        Assert.Equal((QuoteEventKind.Sent, 1, made.CreatedByName), Said(sent.Events[^1]));
        Assert.NotEqual(made.RowVersion, sent.RowVersion);
        // Only what was sent can be ordered.
        Assert.Equal(made.Current.Lines.Select(l => l with { OpenQuantity = l.Quantity }), sent.Current.Lines);

        using var saved = await admin.SaveDraftAsync(sent, form with { Subject = "Başka" });
        await RefusedAsync(saved, QuoteWriter.SentMessage);
        await RefusedAsync(await admin.ActAsync(sent, Send, sent.Current.RowVersion), QuoteActions.SentAlreadyMessage);
        await RefusedAsync(await admin.DiscardAsync(sent), QuoteActions.NoDraftMessage);
        Assert.Equivalent(sent, await admin.QuoteAsync(made.Id), strict: true);
    }

    [Fact]
    public async Task What_is_missing_is_refused_at_its_field_and_nothing_is_sent()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var unit = (await admin.CreateUnitAsync()).Id;
        var party = await admin.CreateCustomerAsync();
        SaveQuoteAlternative Other(decimal? net) => new(null, "Başka", "TRY", 20, NetPrice: net);

        foreach (var (field, form) in new[]
        {
            ("lines", Form(party)),
            ("lines[1].netPrice", Form(party, Text(unit), Text(unit, net: null))),
            ("lines[1].alternatives[1].netPrice", Form(party, Text(unit), Text(unit) with { Alternatives = [Other(1), Other(null)] })),
            ("validUntil", Form(party, Text(unit)) with { QuoteDate = Today.AddDays(-9), ValidUntil = Today.AddDays(-1) }),
        })
        {
            var made = await admin.CreateQuoteAsync(form);
            using var response = await admin.ActAsync(made, Send, made.Current.RowVersion);
            Assert.Equal(field, (await StockOperationTestData.FieldErrorAsync(response)).Field);
            var stands = await admin.QuoteAsync(made.Id);
            Assert.Equal((QuoteStatus.Draft, 1), (stands.Status, stands.Events.Count));
        }
    }

    [Fact]
    public async Task A_new_revision_is_a_draft_of_what_the_sent_one_says_with_todays_dates()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var party = await admin.CreateCustomerAsync();
        var person = await admin.CreateContactAsync(party);
        var setup = await admin.CreateSetupAsync();
        var request = setup.ProductRequest("6205");
        var card = await admin.CreateProductAsync(request);
        var form = Form(
            party,
            new SaveQuoteLine(card.Id, "Yazıldığı gibi", 4, setup.Unit.Id, "USD", 20, 10, 50, 5, "Stoktan", Alternatives: [new(null, "Başka", "EUR", 10, NetPrice: 9, Code: "X")]),
            Text(setup.Unit.Id)) with
        {
            QuoteDate = Today.AddDays(-30), ValidUntil = Today.AddDays(1), ContactId = person.Id, Subject = "Konu", PaymentTerms = "30 gün", DeliveryTerms = "Fabrika",
            Notes = "Not", InternalNote = "İç", ShowDiscount = true, InfoRateUsd = 41.2m, InfoRateEur = 48m,
        };
        var sent = await admin.SentAsync(await admin.CreateQuoteAsync(form));
        // The card has another brand by now; the quote keeps what it said.
        using var changed = await admin.PutAsJsonAsync($"/api/products/{card.Id}", request with { BrandId = (await admin.CreateSetupAsync()).Brand.Id }, Ct);
        changed.EnsureSuccessStatusCode();

        var revised = await admin.DoneAsync(sent, Revise, sent.RowVersion);

        var (old, draft) = (sent.Current, revised.Current);
        Assert.Equal((2, Today, Today.AddDays(15), null, null), (draft.No, draft.QuoteDate, draft.ValidUntil, draft.SentAt, draft.SentByName));
        Assert.Equal(
            old with { No = 0, QuoteDate = default, ValidUntil = default, SentAt = null, SentByName = null, RowVersion = null, Lines = [] },
            draft with { No = 0, QuoteDate = default, ValidUntil = default, RowVersion = null, Lines = [] });
        Assert.Equal(old.Lines.Select(l => WithoutIds(l) with { OpenQuantity = null }), draft.Lines.Select(WithoutIds));
        Assert.Equal((setup.Brand.Name, 4m), (draft.Lines[0].BrandName, draft.Lines[0].Alternatives[0].Quantity));
        Assert.Equal((QuoteStatus.Sent, 2, 2), (revised.Status, revised.DraftRevisionNo, revised.Revisions.Count));
        Assert.Equal((QuoteEventKind.RevisionOpened, 2, sent.CreatedByName), Said(revised.Events[^1]));

        await RefusedAsync(await admin.ActAsync(revised, Revise, revised.RowVersion), QuoteActions.DraftOpenMessage);

        // Sending R2 makes it the valid one; R1 is read as it was, but nothing of it can be ordered any more.
        var again = await admin.SentAsync(await admin.SavedDraftAsync(revised, form with { QuoteDate = Today, ValidUntil = Today, Lines = [Text(setup.Unit.Id, "Yeni")] }));
        Assert.Equal((QuoteStatus.Sent, null, "Yeni"), (again.Status, again.DraftRevisionNo, Assert.Single(again.Current.Lines).Description));
        Assert.Equivalent(old with { Lines = [.. old.Lines.Select(l => l with { OpenQuantity = null })] }, await admin.GetFromJsonAsync<QuoteRevisionInfo>($"{Quotes}/{sent.Id}/revisions/1", Ct), strict: true);
        Assert.Equal(3, (await admin.DoneAsync(again, Revise, again.RowVersion)).Current.No);

        static QuoteLineInfo WithoutIds(QuoteLineInfo line) => line with { Id = default, Alternatives = [.. line.Alternatives.Select(WithoutIds)] };
    }

    [Fact]
    public async Task Only_a_draft_beside_a_sent_revision_is_deleted()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (made, form) = await DraftAsync(admin);
        await RefusedAsync(await admin.DiscardAsync(made), QuoteActions.FirstDraftMessage);
        var sent = await admin.SentAsync(made);
        var opened = await admin.DoneAsync(sent, Revise, sent.RowVersion);
        var saved = await admin.SavedDraftAsync(opened, form with { Subject = "Kaydedildi" });

        // Somebody saved it after the window was opened.
        await StaleAsync(await admin.DiscardAsync(opened));
        var left = await ReadAsync(await admin.DiscardAsync(saved));

        Assert.Equal((1, null, 1), (left.Current.No, left.DraftRevisionNo, left.Revisions.Count));
        Assert.Equal((QuoteEventKind.RevisionDiscarded, 2, made.CreatedByName), Said(left.Events[^1]));
        Assert.Equal(1, await ReportingModuleTests.ScalarAsync(
            factory, $"SELECT COUNT(*) FROM crm.QuoteLines l JOIN crm.QuoteRevisions r ON r.Id = l.RevisionId WHERE r.QuoteId = '{made.Id}'"));
        Assert.Equal(2, (await admin.DoneAsync(left, Revise, left.RowVersion)).Current.No);
    }

    [Fact]
    public async Task A_closed_quote_takes_nothing_until_it_is_opened_again()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (made, form) = await DraftAsync(admin);
        await RefusedAsync(await admin.ActAsync(made, Reopen, made.RowVersion), QuoteActions.OpenMessage);
        await RefusedAsync(await admin.ActAsync(made, Revise, made.RowVersion), QuoteActions.NeverSentMessage);
        var sent = await admin.SentAsync(made);
        var open = await admin.DoneAsync(sent, Revise, sent.RowVersion);

        var lost = await ReadAsync(await admin.CloseAsync(open, new(QuoteCloseKind.Lost, QuoteLossReason.DeliveryTime, " Geç kaldık ")));
        Assert.Equal((QuoteStatus.Lost, QuoteCloseKind.Lost, QuoteLossReason.DeliveryTime, "Geç kaldık", made.CreatedByName),
            (lost.Status, lost.CloseKind, lost.LossReason, lost.CloseNote, lost.ClosedByName));
        Assert.NotNull(lost.ClosedAt);

        foreach (var action in new[] { Send, Revise })
        {
            await RefusedAsync(await admin.ActAsync(lost, action, action == Send ? lost.Current.RowVersion : lost.RowVersion), QuoteActions.ClosedMessage);
        }

        await RefusedAsync(await admin.DiscardAsync(lost), QuoteActions.ClosedMessage);
        await RefusedAsync(await admin.CloseAsync(lost, new(QuoteCloseKind.Closed)), QuoteActions.ClosedMessage);
        using var saved = await admin.SaveDraftAsync(lost, form);
        await RefusedAsync(saved, "Teklif kapatıldı. Başka bir sekmede yeniden açıp burada Kaydet'e basabilirsiniz; yazdıklarınız duruyor.");

        var reopened = await admin.DoneAsync(lost, Reopen, lost.RowVersion);
        Assert.Equal((QuoteStatus.Sent, 2, null, null), (reopened.Status, reopened.DraftRevisionNo, reopened.CloseKind, reopened.LossReason));
        Assert.Equal((null, null, null), (reopened.CloseNote, reopened.ClosedAt, reopened.ClosedByName));
        // The history still says how it was closed.
        Assert.Equal([QuoteEventKind.Closed, QuoteEventKind.Reopened], reopened.Events.TakeLast(2).Select(e => e.Kind));
        var closing = reopened.Events[^2];
        Assert.Equal((QuoteCloseKind.Lost, QuoteLossReason.DeliveryTime, "Geç kaldık", 2), (closing.CloseKind, closing.LossReason, closing.Note, closing.RevisionNo));
        // As the refusal says: the form that was refused is saved now, with the version it had.
        var both = await admin.SentAsync(await admin.SavedDraftAsync(lost, form));
        Assert.Equal(3, (await admin.DoneAsync(both, Revise, both.RowVersion)).Current.No);
    }

    [Fact]
    public async Task A_first_draft_may_be_closed_and_a_wrong_closing_is_refused_at_its_field()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (made, _) = await DraftAsync(admin);

        foreach (var (field, request) in new[]
        {
            ("kind", new CloseQuoteRequest(0)),
            ("lossReason", new(QuoteCloseKind.Closed, QuoteLossReason.Price)),
            ("note", new(QuoteCloseKind.Lost, Note: new string('n', QuoteLimits.Notes + 1))),
        })
        {
            using var refused = await admin.CloseAsync(made, request);
            Assert.Equal(field, (await StockOperationTestData.FieldErrorAsync(refused)).Field);
        }

        var closed = await ReadAsync(await admin.CloseAsync(made, new(QuoteCloseKind.Closed, Note: new string('ğ', QuoteLimits.Notes))));
        Assert.Equal((QuoteStatus.Closed, null, QuoteLimits.Notes), (closed.Status, closed.LossReason, closed.CloseNote!.Length));
    }

    [Fact]
    public async Task An_old_version_is_refused_and_a_missing_one_asked_for()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (made, form) = await DraftAsync(admin);
        var saved = await admin.SavedDraftAsync(made, form with { Subject = "Yeni" });
        await StaleAsync(await admin.ActAsync(made, Send, made.Current.RowVersion));
        var sent = await admin.SentAsync(saved);

        await StaleAsync(await admin.ActAsync(sent, Revise, made.RowVersion));
        await StaleAsync(await admin.CloseAsync(made, new(QuoteCloseKind.Lost)));
        var closed = await ReadAsync(await admin.CloseAsync(sent, new(QuoteCloseKind.Lost)));
        await StaleAsync(await admin.ActAsync(sent, Reopen, sent.RowVersion));
        foreach (var action in new[] { Send, Revise, Close, Reopen })
        {
            using var missing = action == Close
                ? await admin.PostAsJsonAsync(Address(made, Close), new CloseQuoteRequest(QuoteCloseKind.Lost), Ct)
                : await admin.ActAsync(closed, action, null);
            Assert.Equal("rowVersion", (await StockOperationTestData.FieldErrorAsync(missing)).Field);
        }

        Assert.Equal(3, (await admin.QuoteAsync(made.Id)).Events.Count);
    }

    /// <summary>The answer was lost and the client sends the same again: it hears the quote as it stands, and nothing is done twice.</summary>
    [Fact]
    public async Task The_same_request_sent_again_does_nothing_twice()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (made, _) = await DraftAsync(admin);
        var closing = new CloseQuoteRequest(QuoteCloseKind.Lost, QuoteLossReason.Price, "Not");
        async Task<QuoteDetail> TwiceAsync(Func<Task<HttpResponseMessage>> request)
        {
            var first = await ReadAsync(await request());
            Assert.Equivalent(first, await ReadAsync(await request()), strict: true);
            return first;
        }

        var sent = await TwiceAsync(() => admin.ActAsync(made, Send, made.Current.RowVersion));
        var opened = await TwiceAsync(() => admin.ActAsync(sent, Revise, sent.RowVersion));
        var left = await TwiceAsync(() => admin.DiscardAsync(opened));
        // Late, after the draft is gone: it brings back none.
        Assert.Null((await admin.DoneAsync(sent, Revise, sent.RowVersion)).DraftRevisionNo);
        var closed = await TwiceAsync(() => admin.CloseAsync(left, closing));
        await RefusedAsync(await admin.CloseAsync(left, closing with { Note = "Başka" }), QuoteActions.ClosedMessage);
        var reopened = await TwiceAsync(() => admin.ActAsync(closed, Reopen, closed.RowVersion));

        Assert.Equal(
            [QuoteEventKind.Created, QuoteEventKind.Sent, QuoteEventKind.RevisionOpened, QuoteEventKind.RevisionDiscarded, QuoteEventKind.Closed, QuoteEventKind.Reopened],
            reopened.Events.Select(e => e.Kind));
    }

    /// <summary>The answer was lost and somebody else acted before the repeat: it undoes nothing of theirs and answers the quote as they left it.</summary>
    [Fact]
    public async Task A_late_repeat_leaves_what_others_did_in_between()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        using var other = await SignedInAsync(admin, CrmPermissions.QuotesView, CrmPermissions.QuotesManage);
        async Task<QuoteDetail> SentQuoteAsync() => await admin.SentAsync((await DraftAsync(admin)).Quote);
        async Task RepeatedAsync(Func<Task<HttpResponseMessage>> first, Func<QuoteDetail, Task<QuoteDetail>> between, Action<QuoteDetail> stands)
        {
            var left = await between(await ReadAsync(await first()));
            var repeated = await ReadAsync(await first());
            Assert.Equivalent(left, repeated, strict: true);
            stands(repeated);
        }

        var closing = await SentQuoteAsync();
        await RepeatedAsync(
            () => admin.CloseAsync(closing, new(QuoteCloseKind.Lost)), closed => other.DoneAsync(closed, Reopen, closed.RowVersion),
            quote => Assert.Equal((QuoteStatus.Sent, null), (quote.Status, quote.CloseKind)));
        var sending = await SentQuoteAsync();
        await RepeatedAsync(
            () => admin.ActAsync(sending, Revise, sending.RowVersion), draft => other.SentAsync(draft),
            quote => Assert.Equal((2, true), (quote.Current.No, quote.Current.SentAt is not null)));
        var deleting = await SentQuoteAsync();
        await RepeatedAsync(
            () => admin.ActAsync(deleting, Revise, deleting.RowVersion), async draft => await ReadAsync(await other.DiscardAsync(draft)),
            quote => Assert.Equal((1, null), (quote.Current.No, quote.DraftRevisionNo)));
    }

    /// <summary>A draft deleted while it is saved or sent: whoever came second is refused.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Of_a_deletion_of_the_draft_and_a_save_or_a_sending_at_once_one_is_done(bool saves)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        for (var round = 0; round < 10; round++)
        {
            var (made, form) = await DraftAsync(admin);
            var sent = await admin.SentAsync(made);
            var draft = await admin.DoneAsync(sent, Revise, sent.RowVersion);

            var deleting = admin.DiscardAsync(draft);
            var writing = saves ? admin.SaveDraftAsync(draft, form with { Subject = "Son" }) : admin.ActAsync(draft, Send, draft.Current.RowVersion);
            var (deleted, written) = (await deleting, await writing);

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], new[] { deleted.StatusCode, written.StatusCode }.Order());
            var stands = await admin.QuoteAsync(made.Id);
            Assert.Equal(deleted.StatusCode == HttpStatusCode.OK ? 1 : 2, stands.Revisions.Count);
            Assert.Equal(stands.Revisions.Count, stands.Current.No);
            Assert.Single(stands.Current.Lines);
        }
    }

    [Theory]
    [InlineData(Send)]
    [InlineData(Revise)]
    public async Task Of_two_users_at_once_one_does_it_and_the_other_is_refused(string action)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        using var other = await SignedInAsync(admin, CrmPermissions.QuotesView, CrmPermissions.QuotesManage);
        for (var round = 0; round < 5; round++)
        {
            var (quote, _) = await DraftAsync(admin);
            quote = action == Send ? quote : await admin.SentAsync(quote);
            var version = action == Send ? quote.Current.RowVersion : quote.RowVersion;

            var answers = await Task.WhenAll(admin.ActAsync(quote, action, version), other.ActAsync(quote, action, version));

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], answers.Select(a => a.StatusCode).Order());
            var stands = await admin.QuoteAsync(quote.Id);
            Assert.Equal((action == Send ? 1 : 2, quote.Events.Count + 1), (stands.Revisions.Count, stands.Events.Count));
        }
    }

    /// <summary>One user tapping twice: both are answered, and it is done once.</summary>
    [Theory]
    [InlineData(Send)]
    [InlineData(Revise)]
    public async Task Of_one_user_twice_at_once_it_is_done_once(string action)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (quote, _) = await DraftAsync(admin);
        quote = action == Send ? quote : await admin.SentAsync(quote);
        var version = action == Send ? quote.Current.RowVersion : quote.RowVersion;

        var answers = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => admin.ActAsync(quote, action, version)));

        Assert.All(answers, a => Assert.Equal(HttpStatusCode.OK, a.StatusCode));
        var stands = await admin.QuoteAsync(quote.Id);
        Assert.Equal((action == Send ? 1 : 2, quote.Events.Count + 1), (stands.Revisions.Count, stands.Events.Count));
    }

    [Fact]
    public async Task A_save_against_a_sending_is_sent_whole_or_not_at_all()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        for (var round = 0; round < 10; round++)
        {
            var (made, form) = await DraftAsync(admin);

            var saving = admin.SaveDraftAsync(made, form with { Subject = "Son", Lines = [.. form.Lines!, .. form.Lines!] });
            var sending = admin.ActAsync(made, Send, made.Current.RowVersion);
            var (saved, sent) = (await saving, await sending);

            // Whoever came second was refused: what was sent is what the sender saw.
            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], new[] { saved.StatusCode, sent.StatusCode }.Order());
            var stands = await admin.QuoteAsync(made.Id);
            var was = saved.StatusCode == HttpStatusCode.OK ? (QuoteStatus.Draft, "Son", 2) : (QuoteStatus.Sent, null, 1);
            Assert.Equal(was, (stands.Status, stands.Current.Subject, stands.Current.Lines.Count));
        }
    }

    [Fact]
    public async Task Of_a_closing_and_a_revising_at_once_one_is_done()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        for (var round = 0; round < 10; round++)
        {
            var sent = await admin.SentAsync((await DraftAsync(admin)).Quote);

            var closing = admin.CloseAsync(sent, new(QuoteCloseKind.Closed));
            var revising = admin.ActAsync(sent, Revise, sent.RowVersion);
            var (closed, revised) = (await closing, await revising);

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], new[] { closed.StatusCode, revised.StatusCode }.Order());
            var stands = await admin.QuoteAsync(sent.Id);
            Assert.Equal(closed.StatusCode == HttpStatusCode.OK ? (QuoteStatus.Closed, 1) : (QuoteStatus.Sent, 2), (stands.Status, stands.Revisions.Count));
        }
    }

    /// <summary>Whatever writes, the database keeps a sent revision; only the card of a line is still tied.</summary>
    [Fact]
    public async Task The_database_refuses_a_change_of_a_sent_revision()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var sent = await admin.SentAsync((await DraftAsync(admin)).Quote);
        var (line, unsent) = (sent.Current.Lines[0].Id, (await DraftAsync(admin)).Quote);
        var ofQuote = $"WHERE QuoteId = '{sent.Id}'";
        // Without lines, so that no foreign key stops the deletion first.
        var empty = await admin.CreateQuoteAsync(Form(await admin.CreateCustomerAsync()));
        await MarkSentAsync(factory, empty.Id);

        foreach (var sql in new[]
        {
            $"UPDATE crm.QuoteRevisions SET Subject = 'x' {ofQuote}",
            $"UPDATE crm.QuoteRevisions SET SentAt = NULL {ofQuote}",
            $"UPDATE crm.QuoteLines SET Description = LOWER(Description) WHERE Id = '{line}'",
            $"UPDATE crm.QuoteLines SET NetPrice = 1, OrderProductId = NEWID() WHERE Id = '{line}'",
            $"UPDATE crm.QuoteLines SET RevisionId = (SELECT Id FROM crm.QuoteRevisions WHERE QuoteId = '{unsent.Id}'), [LineNo] = 9 WHERE Id = '{line}'",
            $"UPDATE crm.QuoteLines SET RevisionId = (SELECT Id FROM crm.QuoteRevisions {ofQuote}), [LineNo] = 9 WHERE Id = '{unsent.Current.Lines[0].Id}'",
            $"DELETE crm.QuoteLines WHERE Id = '{line}'",
            // Every collation passes over spaces at the end, and over the case of a currency.
            $"UPDATE crm.QuoteLines SET Description = Description + N'  ' WHERE Id = '{line}'",
            $"UPDATE crm.QuoteLines SET Currency = 'try' WHERE Id = '{line}'",
            $"UPDATE crm.QuoteLines SET DiscountSource = 3 WHERE Id = '{line}'",
            $"UPDATE crm.QuoteLines SET DiscountSourceText = 'x' WHERE Id = '{line}'",
            $"""
            INSERT crm.QuoteLines (Id, RevisionId, [LineNo], Description, Quantity, UnitId, UnitName, Currency, VatRate)
            SELECT NEWID(), RevisionId, 9, Description, Quantity, UnitId, UnitName, Currency, VatRate FROM crm.QuoteLines WHERE Id = '{line}'
            """,
            $"DELETE crm.QuoteRevisions WHERE QuoteId = '{empty.Id}'",
            $"UPDATE crm.QuoteEvents SET Note = 'x' {ofQuote}",
            $"DELETE crm.QuoteEvents {ofQuote}",
        })
        {
            Assert.Equal(50001, (await Assert.ThrowsAsync<SqlException>(() => ReportingModuleTests.ScalarAsync(factory, sql + "; SELECT 1"))).Number);
        }

        Assert.Equal(1, await ReportingModuleTests.ScalarAsync(factory, $"UPDATE crm.QuoteLines SET OrderProductId = NEWID() WHERE Id = '{line}'; SELECT @@ROWCOUNT"));
        var stands = await admin.QuoteAsync(sent.Id);
        Assert.NotNull(stands.Current.Lines[0].OrderProductId);
        Assert.Equal(sent.Current.Lines[0], stands.Current.Lines[0] with { OrderProductId = null });
    }

    /// <summary>A column added to the lines later must be guarded too, a text by its bytes.</summary>
    [Fact]
    public async Task The_guard_of_the_lines_names_every_column_but_the_tied_card() =>
        Assert.Equal(0, await ReportingModuleTests.ScalarAsync(
            factory,
            """
            SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('crm.QuoteLines') AND name <> 'OrderProductId'
              AND CHARINDEX(
                CASE WHEN collation_name IS NULL THEN '[' + name + ']' ELSE 'CONVERT(varbinary(max), [' + name + '])' END,
                ISNULL(OBJECT_DEFINITION(OBJECT_ID('crm.TR_QuoteLines_Sent')), '')) = 0
            """));

    [Fact]
    public async Task The_actions_need_the_right_to_write_quotes_and_a_quote_of_the_company()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (made, _) = await DraftAsync(admin);
        using var viewer = await SignedInAsync(admin, CrmPermissions.QuotesView);
        using var writer = await SignedInAsync(admin, CrmPermissions.QuotesManage);
        async Task<HttpStatusCode[]> AllAsync(HttpClient client, QuoteDetail quote) =>
        [
            (await client.ActAsync(quote, Send, quote.Current.RowVersion)).StatusCode,
            (await client.ActAsync(quote, Revise, quote.RowVersion)).StatusCode,
            (await client.DiscardAsync(quote)).StatusCode,
            (await client.CloseAsync(quote, new(QuoteCloseKind.Lost))).StatusCode,
            (await client.ActAsync(quote, Reopen, quote.RowVersion)).StatusCode,
        ];

        Assert.All(await AllAsync(viewer, made), status => Assert.Equal(HttpStatusCode.Forbidden, status));
        Assert.All(await AllAsync(admin, made with { Id = Guid.NewGuid() }), status => Assert.Equal(HttpStatusCode.NotFound, status));
        Assert.Equal(QuoteStatus.Sent, (await writer.SentAsync(made)).Status);
    }

    /// <summary>The title a quote was sent with stays when the card gets another.</summary>
    [Fact]
    public async Task A_revision_keeps_the_title_the_quote_was_sent_with()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var party = await admin.CreatePartyAsync(isSupplier: false);
        var form = Form(party.Id, Text((await admin.CreateUnitAsync()).Id));
        var sent = await admin.SentAsync(await admin.CreateQuoteAsync(form));
        using var renamed = await admin.PutAsJsonAsync($"/api/parties/{party.Id}", new SavePartyRequest("Yeni Unvan", PartyKind.Company, IsCustomer: true), Ct);
        renamed.EnsureSuccessStatusCode();

        var saved = await admin.SavedDraftAsync(await admin.DoneAsync(sent, Revise, sent.RowVersion), form);

        Assert.Equal(party.Title, saved.PartyTitle);
    }

    /// <summary>Said to somebody who looks at the quote, not to one who edits it.</summary>
    internal const string Changed = "Teklif bu arada değişti; son haline bakıp yeniden deneyin.";

    private static (QuoteEventKind Kind, int? RevisionNo, string? ByName) Said(QuoteEventInfo entry) => (entry.Kind, entry.RevisionNo, entry.ByName);

    private static async Task<(QuoteDetail Quote, SaveQuoteRequest Form)> DraftAsync(HttpClient admin)
    {
        var form = Form(await admin.CreateCustomerAsync(), Text((await admin.CreateUnitAsync()).Id));
        return (await admin.CreateQuoteAsync(form), form);
    }

    private static async Task RefusedAsync(HttpResponseMessage response, string message)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(message, (await StockOperationTestData.ProblemAsync(response)).GetProperty("detail").GetString());
    }

    private static Task StaleAsync(HttpResponseMessage response) => RefusedAsync(response, Changed);

    private async Task<HttpClient> SignedInAsync(HttpClient admin, params string[] permissions) =>
        (await factory.SignedInWithAsync(admin, "teklif." + Guid.NewGuid().ToString("N")[..8], permissions)).Client;
}

/// <summary>The way back of the migrations of the quotes' actions, on a database of its own.</summary>
public sealed class QuoteMigrationTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    [Fact]
    public async Task The_guards_go_down_with_their_migration_and_come_back_with_it()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await admin.SentAsync(await admin.CreateQuoteAsync(Form(await admin.CreateCustomerAsync(), Text((await admin.CreateUnitAsync()).Id))));
        await using var scope = factory.Services.CreateAsyncScope();
        var migrator = scope.ServiceProvider.GetRequiredService<CrmDbContext>().GetService<IMigrator>();
        Task<int> TriggersAsync() => ReportingModuleTests.ScalarAsync(
            factory, "SELECT COUNT(*) FROM sys.triggers t JOIN sys.tables o ON o.object_id = t.parent_id WHERE SCHEMA_NAME(o.schema_id) = 'crm'");
        var before = await TriggersAsync();

        await migrator.MigrateAsync("Quotes", TestContext.Current.CancellationToken);
        Assert.Equal((4, 0), (before, await TriggersAsync()));

        await migrator.MigrateAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(before, await TriggersAsync());
    }
}

/// <summary>Until when a quote may be sent and is valid: the day turns at midnight in Istanbul, which is 21:00 of the server's clock.</summary>
public sealed class QuoteDayTests(ClockApiFactory factory) : IClassFixture<ClockApiFactory>
{
    [Fact]
    public async Task The_last_valid_day_ends_at_midnight_in_Istanbul()
    {
        var last = Today.AddDays(1);
        var midnight = IstanbulTime.StartOf(last.AddDays(1));
        factory.Clock.Offset = midnight.AddMinutes(-10) - DateTimeOffset.UtcNow;
        using var admin = await factory.SignedInAsAdministratorAsync();
        var form = Form(await admin.CreateCustomerAsync(), Text((await admin.CreateUnitAsync()).Id)) with { ValidUntil = last };
        var (sent, late) = (await admin.CreateQuoteAsync(form), await admin.CreateQuoteAsync(form with { IdempotencyKey = StockOperationTestData.NewKey() }));

        sent = await admin.SentAsync(sent);
        Assert.Equal((QuoteStatus.Sent, false), (sent.Status, sent.Expired));

        // By the server's clock (UTC) it is still the evening of the last day.
        factory.Clock.Offset = midnight.AddMinutes(10) - DateTimeOffset.UtcNow;
        var expired = await admin.QuoteAsync(sent.Id);
        Assert.Equal((QuoteStatus.Expired, true), (expired.Status, expired.Expired));
        using var refused = await admin.ActAsync(late, "send", late.Current.RowVersion);
        Assert.Equal("validUntil", (await StockOperationTestData.FieldErrorAsync(refused)).Field);

        // An expired quote is revised, and the new days are counted from the Istanbul day.
        var revised = await admin.DoneAsync(sent, "revisions", sent.RowVersion);
        Assert.Equal((last.AddDays(1), last.AddDays(16)), (revised.Current.QuoteDate, revised.Current.ValidUntil));
        var again = await admin.SentAsync(revised);
        Assert.Equal((QuoteStatus.Sent, false), (again.Status, again.Expired));
    }
}

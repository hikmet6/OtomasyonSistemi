using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Parties;
using Otomasyon.Modules.Parties.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>"Aday müşteri" (CRM-02): how a card becomes a candidate and a customer, what leaves its state alone, and who still refuses it.</summary>
public sealed partial class PartyCandidateTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const string Both = "Bir cari aynı anda hem müşteri hem aday müşteri olamaz.";
    private const string Again = "Müşteri olmuş bir cari yeniden aday müşteri yapılamaz.";
    private const string Retail = "Perakende carisi aday müşteri yapılamaz.";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>From one state (M: customer, A: candidate, –: neither) with what is asked for: the state after, or the refusal.</summary>
    [Theory]
    [InlineData("M", true, null, "M")]
    [InlineData("M", true, false, "M")]
    [InlineData("M", false, null, "-")]
    [InlineData("M", false, false, "-")]
    [InlineData("M", false, true, Again)]
    [InlineData("M", true, true, Again)]
    [InlineData("A", false, null, "A")]
    [InlineData("A", false, true, "A")]
    [InlineData("A", false, false, "-")]
    [InlineData("A", true, null, "M")]
    [InlineData("A", true, false, "M")]
    [InlineData("A", true, true, Both)]
    [InlineData("-", false, null, "-")]
    [InlineData("-", false, true, "A")]
    [InlineData("-", true, null, "M")]
    [InlineData("-", true, true, Both)]
    public async Task A_save_moves_the_state_only_as_it_may(string from, bool customer, bool? candidate, string expected)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var card = await admin.PostAsync<PartySummary>("/api/parties", Request() with { IsCustomer = from == "M", IsCandidate = from == "A" });
        Assert.Equal(from, StateOf(card));

        using var response = await PutAsync(admin, card, Request() with { IsCustomer = customer, IsCandidate = candidate, RowVersion = card.RowVersion });

        var stored = await GetAsync(admin, card.Id);
        if (expected.Length > 1)
        {
            Assert.Equal(("isCandidate", expected), await StockOperationTestData.FieldErrorAsync(response));
            Assert.Equal(from, StateOf(stored));
            return;
        }

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal((expected, expected), (StateOf((await response.Content.ReadFromJsonAsync<PartySummary>(Ct))!), StateOf(stored)));
        Assert.True(stored.IsSupplier);
    }

    /// <summary>Taking "Müşteri" off the card first is no way round; saving it as a candidate stays refused after any number of saves.</summary>
    [Fact]
    public async Task Whoever_was_a_customer_never_becomes_a_candidate()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var made = await CandidateAsync(admin);
        await ConvertAsync(made.Id);
        foreach (var card in new[] { await admin.CreatePartyAsync(isSupplier: false), made })
        {
            for (var save = 0; save < 2; save++)
            {
                using var saved = await PutAsync(admin, card, Request());
                Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            }

            using var response = await PutAsync(admin, card, Request() with { IsCandidate = true });

            Assert.Equal(("isCandidate", Again), await StockOperationTestData.FieldErrorAsync(response));
            var stored = await GetAsync(admin, card.Id);
            Assert.Equal(("-", true), (StateOf(stored), stored.WasCustomer));
        }
    }

    [Fact]
    public async Task A_new_card_is_not_both()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        using var response = await admin.PostAsJsonAsync("/api/parties", Request() with { IsCustomer = true, IsCandidate = true }, Ct);

        Assert.Equal(("isCandidate", Both), await StockOperationTestData.FieldErrorAsync(response));
    }

    [Fact]
    public async Task The_database_takes_no_candidate_that_is_or_was_a_customer()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var card = await CandidateAsync(admin);
        var former = await admin.CreatePartyAsync(isSupplier: false);
        using var saved = await PutAsync(admin, former, Request());

        await using var scope = factory.Services.CreateAsyncScope();
        var refused = await Assert.ThrowsAsync<SqlException>(() =>
            Database(scope).Database.ExecuteSqlAsync($"UPDATE parties.Parties SET IsCustomer = 1 WHERE Id = {card.Id}", Ct));

        var again = await Assert.ThrowsAsync<SqlException>(() =>
            Database(scope).Database.ExecuteSqlAsync($"UPDATE parties.Parties SET IsCandidate = 1 WHERE Id = {former.Id}", Ct));

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Contains("CK_Parties_Candidate", refused.Message, StringComparison.Ordinal);
        Assert.Contains("CK_Parties_Candidate", again.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Perakende_is_no_candidate_even_after_it_stopped_being_a_customer(bool customer)
    {
        await using var fresh = new OtomasyonApiFactory();
        using var admin = await fresh.SignedInAsAdministratorAsync();
        var id = (await admin.GetFromJsonAsync<PartyListItem>("/api/parties/retail", Ct))!.Id;
        var form = new SavePartyRequest("Tezgah", PartyKind.Individual, IsCustomer: customer);
        using var saved = await admin.PutAsJsonAsync($"/api/parties/{id}", form, Ct);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        using var response = await admin.PutAsJsonAsync($"/api/parties/{id}", form with { IsCustomer = false, IsCandidate = true }, Ct);

        Assert.Equal(("isCandidate", Retail), await StockOperationTestData.FieldErrorAsync(response));
    }

    /// <summary>Opened as a candidate, made a customer by somebody else, then saved: the old window does not bring the candidate back.</summary>
    [Fact]
    public async Task A_window_opened_before_the_card_became_a_customer_is_refused()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var opened = await CandidateAsync(admin);
        await ConvertAsync(opened.Id);
        var form = Request() with { IsCandidate = true, RowVersion = opened.RowVersion };

        using var stale = await PutAsync(admin, opened, form);
        using var unversioned = await PutAsync(admin, opened, form with { RowVersion = null });

        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal(("isCandidate", Again), await StockOperationTestData.FieldErrorAsync(unversioned));
        Assert.Equal("M", StateOf(await GetAsync(admin, opened.Id)));
    }

    /// <summary>A caller that sends no version writes over the conversion, as over any other edit: the card is neither, but it was a customer.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    public async Task A_late_save_without_a_version_takes_the_customer_off_but_not_the_fact(bool? candidate)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var card = await CandidateAsync(admin);
        await ConvertAsync(card.Id);

        using var late = await PutAsync(admin, card, Request() with { IsCandidate = candidate });

        var stored = await GetAsync(admin, card.Id);
        Assert.Equal((HttpStatusCode.OK, "-", true), (late.StatusCode, StateOf(stored), stored.WasCustomer));
    }

    [Fact]
    public async Task Becoming_a_customer_changes_nothing_else_and_may_be_repeated()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var card = await admin.PostAsync<PartySummary>("/api/parties", new SavePartyRequest(
            CatalogTestData.NewName("Aday"), PartyKind.Individual, "1234567890", "Kadıköy", "0216", "a@ornek.com", "İstanbul", IsSupplier: true, IsActive: false, IsCandidate: true));

        var first = await ConvertAsync(card.Id);
        var after = await GetAsync(admin, card.Id);
        var again = await ConvertAsync(card.Id);

        Assert.Equal(new PartyReference(card.Id, card.Code, card.Title, IsSupplier: true, IsActive: false, IsCustomer: true), first.Party);
        Assert.Equal(PartyConversionOutcome.Customer, first.Outcome);
        Assert.Equal(first, again);
        Assert.Equal(card with { IsCustomer = true, IsCandidate = false, WasCustomer = true, UpdatedAt = after.UpdatedAt, RowVersion = after.RowVersion }, after);
        Assert.Equal(after, await GetAsync(admin, card.Id));
        Assert.Equal(new(PartyConversionOutcome.NotFound), await ConvertAsync(Guid.NewGuid()));
    }

    /// <summary>The owner chose "Müşteri değil" while the button was still on somebody's screen.</summary>
    [Fact]
    public async Task A_card_that_is_neither_is_not_made_a_customer()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var card = await admin.PostAsync<PartySummary>("/api/parties", Request());

        var result = await ConvertAsync(card.Id);
        using var pressed = await admin.PostAsync($"/api/parties/{card.Id}/make-customer", null, Ct);

        Assert.Equal((PartyConversionOutcome.NotCandidate, card.Id), (result.Outcome, result.Party!.Id));
        Assert.Equal(HttpStatusCode.Conflict, pressed.StatusCode);
        Assert.Contains("aday müşteri değil", await pressed.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(card, await GetAsync(admin, card.Id));
    }

    /// <summary>Somebody saves the card just before each of the conversion's first writes: it neither throws nor loses the last edit.</summary>
    [Fact]
    public async Task A_conversion_goes_on_after_every_edit_that_gets_in_before_it()
    {
        const int Edits = 8;
        using var admin = await factory.SignedInAsAdministratorAsync();
        var card = await CandidateAsync(admin);
        var (writes, editing) = (0, false);
        PartyConversionResult result;
        using (var commands = new CommandCounter(factory, "PartiesDbContext"))
        {
            commands.Before = text =>
            {
                if (editing || !text.Contains("UPDATE [parties].[Parties]", StringComparison.Ordinal) || ++writes > Edits)
                {
                    return;
                }

                editing = true;
                var saved = Task.Run(() => PutAsync(admin, card, Request() with { Phone = $"0216 {writes}", IsCandidate = true }), Ct).GetAwaiter().GetResult();
                editing = false;
                Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            };
            result = await ConvertAsync(card.Id);
        }

        var after = await GetAsync(admin, card.Id);
        Assert.Equal((Edits + 1, PartyConversionOutcome.Customer), (writes, result.Outcome));
        Assert.Equal(("M", $"0216 {Edits}", true), (StateOf(after), after.Phone, after.IsSupplier));
    }

    [Fact]
    public async Task Many_conversions_at_once_all_find_a_customer()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        for (var round = 0; round < 5; round++)
        {
            var card = await CandidateAsync(admin);

            var found = await StartLine.RunAsync(8, _ => ConvertAsync(card.Id));

            Assert.All(found, party => Assert.True(party.Party is { IsCustomer: true, IsCandidate: false }));
        }
    }

    /// <summary>Whichever comes first, the card ends as a customer, and the edit is either written whole or refused.</summary>
    [Fact]
    public async Task A_conversion_and_an_edit_at_once_lose_nothing_silently()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        for (var round = 0; round < 12; round++)
        {
            var card = await CandidateAsync(admin);
            var edit = Request() with { Phone = "0216 999", IsCandidate = true, RowVersion = round % 2 == 0 ? card.RowVersion : null };

            var answers = await StartLine.RunAsync(2, async i =>
            {
                if (i == 0)
                {
                    await ConvertAsync(card.Id);
                    return HttpStatusCode.OK;
                }

                using var response = await PutAsync(admin, card, edit);
                return response.StatusCode;
            });

            var after = await GetAsync(admin, card.Id);
            Assert.Equal("M", StateOf(after));
            Assert.Contains(answers[1], new[] { HttpStatusCode.OK, HttpStatusCode.Conflict, HttpStatusCode.BadRequest });
            Assert.Equal(answers[1] == HttpStatusCode.OK ? "0216 999" : null, after.Phone);
        }
    }

    [Fact]
    public async Task The_button_needs_the_right_to_manage_parties()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var card = await CandidateAsync(admin);
        var (_, viewer) = await factory.SignedInWithAsync(admin, "aday.gorur", PartiesPermissions.PartiesView, PartiesPermissions.PartiesDetails);
        var (_, manager) = await factory.SignedInWithAsync(admin, "aday.yonetir", PartiesPermissions.PartiesManage);
        using (viewer)
        using (manager)
        {
            using var refused = await viewer.PostAsync($"/api/parties/{card.Id}/make-customer", null, Ct);
            using var unknown = await manager.PostAsync($"/api/parties/{Guid.NewGuid()}/make-customer", null, Ct);
            Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.NotFound), (refused.StatusCode, unknown.StatusCode));
            Assert.Equal("A", StateOf(await GetAsync(admin, card.Id)));

            using var made = await manager.PostAsync($"/api/parties/{card.Id}/make-customer", null, Ct);
            Assert.Equal(HttpStatusCode.OK, made.StatusCode);
            var after = await GetAsync(admin, card.Id);
            Assert.Equal(("M", true), (StateOf(after), after.UpdatedAt is not null));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Sales_and_orders_refuse_a_candidate_until_it_is_a_customer(bool supplier)
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 5);
        var card = await CandidateAsync(world.Admin, supplier);
        var line = new OperationLine(product.Id, 1);
        var sale = new StockOperationRequest(StockOperationTestData.NewKey(), [line], world.Branch.Id, card.Id);
        var order = OrderTestData.Order(world, card.Id, line);
        var refusal = ("partyId", "Müşteri olarak işaretli bir cari seçin.");

        using var sold = await world.Admin.OperateAsync("/stock/sales", sale);
        using var ordered = await world.Admin.ReserveAsync(order);
        using var held = await world.Admin.ReserveAsync(StockOperationTestData.Reservation(world, card.Id, line));
        Assert.Equal(refusal, await StockOperationTestData.FieldErrorAsync(sold));
        Assert.Equal(refusal, await StockOperationTestData.FieldErrorAsync(ordered));
        Assert.Equal(refusal, await StockOperationTestData.FieldErrorAsync(held));

        await ConvertAsync(card.Id);
        await world.Admin.ReservedAsync(order with { IdempotencyKey = StockOperationTestData.NewKey() });
    }

    [Fact]
    public async Task Goods_come_in_from_a_candidate_only_when_it_is_a_supplier()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var (only, supplier) = (await CandidateAsync(world.Admin), await CandidateAsync(world.Admin, supplier: true));

        using var refused = await world.Admin.OpenReceiptAsync(ReceiptTestData.Open(world, supplierId: only.Id));
        var opened = await world.Admin.OpenedReceiptAsync(ReceiptTestData.Open(world, supplierId: supplier.Id));

        Assert.Equal("supplierId", (await StockOperationTestData.FieldErrorAsync(refused)).Field);
        Assert.Equal(supplier.Id, opened.SupplierId);
    }

    [Fact]
    public async Task Other_modules_are_told_who_is_a_candidate()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (candidate, customer) = (await CandidateAsync(admin), await admin.CreatePartyAsync(isSupplier: false));

        await using var scope = factory.Services.CreateAsyncScope();
        var directory = scope.ServiceProvider.GetRequiredService<IPartyDirectory>();
        var many = await directory.FindManyAsync([candidate.Id, customer.Id], Ct);
        var byCode = await directory.FindByCodesAsync([candidate.Code, customer.Code], Ct);

        Assert.True((await directory.FindAsync(candidate.Id, Ct))!.IsCandidate);
        Assert.Equal((true, false), (many[candidate.Id].IsCandidate, many[customer.Id].IsCandidate));
        Assert.Equal((true, false), (byCode[candidate.Code].IsCandidate, byCode[customer.Code].IsCandidate));
    }

    /// <summary>
    /// The columns come to a filled table: nobody is a candidate, the roles of today are remembered, and all else is what it was; only
    /// the version of a card with a role moves.
    /// </summary>
    [Fact]
    public async Task The_migration_leaves_every_card_as_it_was()
    {
        await using var filled = new OtomasyonApiFactory();
        using var admin = await filled.SignedInAsAdministratorAsync();
        foreach (var (customer, supplier, active) in new[] { (true, false, true), (false, true, true), (true, true, false), (false, false, true) })
        {
            await admin.PostAsync<PartySummary>("/api/parties", new SavePartyRequest(
                CatalogTestData.NewName("Eski"), PartyKind.Company, Phone: "0216", IsCustomer: customer, IsSupplier: supplier, IsActive: active));
        }

        await using var scope = filled.Services.CreateAsyncScope();
        var db = Database(scope);
        var migrator = db.GetService<IMigrator>();
        var migrations = db.Database.GetMigrations().ToList();
        var own = migrations.FindIndex(m => m.EndsWith("_PartyCandidate", StringComparison.Ordinal));
        var before = await RowsAsync(db);
        await migrator.MigrateAsync(migrations[own - 1], Ct);
        Assert.Equal(before.Select(row => Own().Replace(row, string.Empty)), await RowsAsync(db));

        await migrator.MigrateAsync(cancellationToken: Ct);

        Assert.Equal(5, before.Count);
        Assert.All(before, row => Assert.Contains("\"IsCandidate\":false", row, StringComparison.Ordinal));
        Assert.Equal(before, await RowsAsync(db));
        Assert.Equal([(true, false), (true, false), (false, true), (true, true), (false, false)], before.Select(row => (Has(row, "WasCustomer"), Has(row, "WasSupplier"))));

        static bool Has(string row, string flag) => row.Contains($"\"{flag}\":true", StringComparison.Ordinal);
    }

    [GeneratedRegex(",\"(IsCandidate|WasCustomer|WasSupplier)\":(true|false)")]
    private static partial Regex Own();

    private static async Task<List<string>> RowsAsync(DbContext db)
    {
        var columns = await db.Database.SqlQueryRaw<string>("SELECT name AS Value FROM sys.columns WHERE object_id = OBJECT_ID('parties.Parties') AND name <> 'RowVersion'").ToListAsync(Ct);
        var list = string.Join(", ", columns.Order(StringComparer.Ordinal).Select(c => $"p.[{c}]"));
#pragma warning disable EF1002 // The column names are the table's own.
        return await db.Database.SqlQueryRaw<string>(
            $"SELECT (SELECT {list} FOR JSON PATH, INCLUDE_NULL_VALUES, WITHOUT_ARRAY_WRAPPER) AS Value FROM parties.Parties p ORDER BY p.Code").ToListAsync(Ct);
#pragma warning restore EF1002
    }

    private static SavePartyRequest Request() => new(CatalogTestData.NewName("Aday"), PartyKind.Company, IsSupplier: true);

    private static Task<PartySummary> CandidateAsync(HttpClient admin, bool supplier = false) =>
        admin.PostAsync<PartySummary>("/api/parties", Request() with { IsSupplier = supplier, IsCandidate = true });

    private static string StateOf(PartySummary card) => (card.IsCustomer, card.IsCandidate) switch
    {
        (true, false) => "M",
        (false, true) => "A",
        (false, false) => "-",
        _ => "ikisi",
    };

    private static Task<HttpResponseMessage> PutAsync(HttpClient client, PartySummary card, SavePartyRequest request) =>
        client.PutAsJsonAsync($"/api/parties/{card.Id}", request, Ct);

    private static async Task<PartySummary> GetAsync(HttpClient client, Guid id) => (await client.GetFromJsonAsync<PartySummary>($"/api/parties/{id}", Ct))!;

    private async Task<PartyConversionResult> ConvertAsync(Guid id)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IPartyConversion>().MakeCustomerAsync(id, Ct);
    }

    private static DbContext Database(AsyncServiceScope scope) =>
        (DbContext)scope.ServiceProvider.GetRequiredService(typeof(PartiesModule).Assembly.GetTypes().Single(t => t.IsSubclassOf(typeof(DbContext))));
}

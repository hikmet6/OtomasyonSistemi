using System.Net;
using System.Net.Http.Json;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;

namespace Otomasyon.IntegrationTests;

public sealed class PartyTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    // Check digits worked out by hand from the official algorithms (see the Parties unit tests).
    private const string ValidVkn = "1111111114";
    private const string ValidTckn = "10000000146";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_party_card_is_created_with_all_its_fields_and_an_automatic_code()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        using var response = await admin.PostAsJsonAsync("/api/parties", new SavePartyRequest(
            "  Örnek Makine Sanayi Ltd. Şti.  ", PartyKind.Company, ValidVkn, "Kadıköy", "0216 555 00 00",
            "satin.alma@ornek.com.tr", "Organize Sanayi Bölgesi 4. Cad. No: 7", IsCustomer: true, IsSupplier: true), Ct);
        var party = await response.Content.ReadFromJsonAsync<PartySummary>(Ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal($"/api/parties/{party!.Id}", response.Headers.Location?.ToString());
        Assert.Matches(@"^C-\d{6}$", party.Code);
        Assert.Equal("Örnek Makine Sanayi Ltd. Şti.", party.Title);
        Assert.Equal(PartyKind.Company, party.Kind);
        Assert.Equal(ValidVkn, party.TaxNumber);
        Assert.Equal("Kadıköy", party.TaxOffice);
        Assert.Equal("0216 555 00 00", party.Phone);
        Assert.Equal("satin.alma@ornek.com.tr", party.Email);
        Assert.Equal("Organize Sanayi Bölgesi 4. Cad. No: 7", party.Address);
        Assert.True(party.IsCustomer);
        Assert.True(party.IsSupplier);
        Assert.True(party.IsActive);
    }

    [Fact]
    public async Task Codes_count_up_one_by_one()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        var first = await CreateAsync(admin, new("Sıra Bir", PartyKind.Company));
        var second = await CreateAsync(admin, new("Sıra İki", PartyKind.Company));

        Assert.Equal(Number(first) + 1, Number(second));
    }

    [Fact]
    public async Task The_first_party_of_a_new_installation_follows_Perakende()
    {
        await using var fresh = new OtomasyonApiFactory();
        using var admin = await fresh.SignedInAsAdministratorAsync();

        var party = await CreateAsync(admin, new("İlk Cari", PartyKind.Individual));

        // C-000001 is the card opened with the installation (T2-08, K11).
        Assert.Equal("C-000002", party.Code);
    }

    [Fact]
    public async Task A_party_without_tax_number_phone_and_the_rest_is_fine()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        var party = await CreateAsync(admin, new("Peşin Müşteri", PartyKind.Individual));

        Assert.Null(party.TaxNumber);
        Assert.Null(party.Email);
        Assert.False(party.IsCustomer);
    }

    [Theory]
    [InlineData("", "title")]
    [InlineData("   ", "title")]
    public async Task A_title_is_required(string title, string field)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        using var response = await admin.PostAsJsonAsync("/api/parties", new SavePartyRequest(title, PartyKind.Company), Ct);

        await BranchTests.AssertValidationAsync(response, field);
    }

    [Fact]
    public async Task Over_long_fields_and_a_malformed_email_are_refused()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        using var title = await admin.PostAsJsonAsync("/api/parties", new SavePartyRequest(new string('a', 201), PartyKind.Company), Ct);
        using var email = await admin.PostAsJsonAsync("/api/parties", new SavePartyRequest("Mail", PartyKind.Company, Email: "mail-degil"), Ct);
        using var kind = await admin.PostAsJsonAsync("/api/parties", new SavePartyRequest("Tür", (PartyKind)9), Ct);

        await BranchTests.AssertValidationAsync(title, "title");
        await BranchTests.AssertValidationAsync(email, "email");
        await BranchTests.AssertValidationAsync(kind, "kind");
    }

    [Theory]
    [InlineData("12345abcde", "rakam")]
    [InlineData("123456789", "rakam")]
    [InlineData("11111111111", "rakam")]
    public async Task A_malformed_tax_number_gets_the_shape_message_and_a_wrong_check_digit_the_check_message(string number, string expectedPart)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        using var shape = await admin.PostAsJsonAsync("/api/parties", new SavePartyRequest("Şekil", PartyKind.Individual, number), Ct);
        using var digit = await admin.PostAsJsonAsync("/api/parties", new SavePartyRequest("Hane", PartyKind.Company, "1111111115"), Ct);

        var shapeText = await shape.Content.ReadAsStringAsync(Ct);
        var digitText = await digit.Content.ReadAsStringAsync(Ct);
        if (number == "11111111111")
        {
            // Well-shaped 11 digits: only the check digits are wrong.
            Assert.DoesNotContain("yalnızca rakam", shapeText, StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains("yalnızca " + expectedPart, shapeText, StringComparison.Ordinal);
        }

        Assert.Contains("kontrol hanesi", digitText, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(PartyKind.Company, ValidVkn, true)]
    [InlineData(PartyKind.Company, "1111111115", false)] // wrong VKN check digit
    [InlineData(PartyKind.Company, "111111111", false)] // 9 digits
    [InlineData(PartyKind.Company, ValidTckn, false)] // a company has a VKN, not a TCKN
    [InlineData(PartyKind.Individual, ValidTckn, true)]
    [InlineData(PartyKind.Individual, "10000000147", false)] // wrong TCKN check digit
    [InlineData(PartyKind.Individual, ValidVkn, true)] // a sole proprietor may be known by a VKN
    [InlineData(PartyKind.Individual, "12345", false)]
    [InlineData(PartyKind.Individual, "1000000014a", false)]
    public async Task A_tax_number_is_checked_as_a_vkn_or_a_tckn(PartyKind kind, string number, bool accepted)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        using var response = await admin.PostAsJsonAsync("/api/parties", new SavePartyRequest("Vergi Denemesi", kind, number), Ct);

        if (accepted)
        {
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        }
        else
        {
            await BranchTests.AssertValidationAsync(response, "taxNumber");
        }
    }

    [Fact]
    public async Task A_party_card_changes_and_can_be_made_passive_but_keeps_its_code()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var party = await CreateAsync(admin, new("Eski Unvan", PartyKind.Company, IsCustomer: true));

        using var update = await admin.PutAsJsonAsync($"/api/parties/{party.Id}", new SavePartyRequest(
            "Yeni Unvan", PartyKind.Individual, ValidTckn, "Üsküdar", "0532 000 00 00", "yeni@ornek.com.tr", "Yeni adres",
            IsCustomer: false, IsSupplier: true, IsActive: false), Ct);
        var updated = await update.Content.ReadFromJsonAsync<PartySummary>(Ct);
        var fetched = await admin.GetFromJsonAsync<PartySummary>($"/api/parties/{party.Id}", Ct);

        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.Equal(party.Code, updated!.Code);
        Assert.Equal("Yeni Unvan", updated.Title);
        Assert.Equal(PartyKind.Individual, updated.Kind);
        Assert.Equal(ValidTckn, updated.TaxNumber);
        Assert.False(updated.IsCustomer);
        Assert.True(updated.IsSupplier);
        Assert.False(updated.IsActive);
        Assert.NotNull(updated.UpdatedAt);
        Assert.Equal(updated.Title, fetched!.Title);
    }

    [Fact]
    public async Task An_unknown_party_is_not_found()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        using var get = await admin.GetAsync($"/api/parties/{Guid.NewGuid()}", Ct);
        using var put = await admin.PutAsJsonAsync($"/api/parties/{Guid.NewGuid()}", new SavePartyRequest("Yok", PartyKind.Company), Ct);

        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, put.StatusCode);
    }

    [Fact]
    public async Task Searching_needs_at_least_three_characters()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        using var two = await admin.GetAsync("/api/parties?q=ab", Ct);
        using var blanks = await admin.GetAsync("/api/parties?q=%20%20%20a", Ct);

        await BranchTests.AssertValidationAsync(two, "q");
        await BranchTests.AssertValidationAsync(blanks, "q");
    }

    [Fact]
    public async Task Searching_finds_by_a_part_of_the_title_ignoring_case_and_by_code_or_tax_number()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var bearing = await CreateAsync(admin, new("Zeta Rulman Dağıtım", PartyKind.Company, ValidVkn, IsSupplier: true));
        var other = await CreateAsync(admin, new("Başka Firma", PartyKind.Company));

        var byTitle = await SearchAsync(admin, "rULm");
        var byCode = await SearchAsync(admin, bearing.Code);
        var byTaxNumber = await SearchAsync(admin, ValidVkn);
        var nothing = await SearchAsync(admin, "yokboyleisim");

        Assert.Contains(byTitle, p => p.Id == bearing.Id);
        Assert.DoesNotContain(byTitle, p => p.Id == other.Id);
        Assert.Contains(byCode, p => p.Id == bearing.Id);
        Assert.Contains(byTaxNumber, p => p.Id == bearing.Id);
        Assert.Empty(nothing);
    }

    [Fact]
    public async Task Search_text_is_not_a_pattern()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await CreateAsync(admin, new("Yüzde Yüz Firma", PartyKind.Company));

        var wildcard = await SearchAsync(admin, "%%%");
        var underscores = await SearchAsync(admin, "___");

        Assert.Empty(wildcard);
        Assert.Empty(underscores);
    }

    [Fact]
    public async Task Suggestions_are_capped_and_ordered_by_title()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        for (var i = 0; i < 25; i++)
        {
            await CreateAsync(admin, new($"Kalabalik Cari {i:D2}", PartyKind.Company));
        }

        var suggestions = await SearchAsync(admin, "kalabalik");

        Assert.Equal(20, suggestions.Count);
        Assert.Equal(suggestions.Select(p => p.Title).Order(StringComparer.Ordinal), suggestions.Select(p => p.Title));
    }

    [Fact]
    public async Task Without_a_search_text_the_list_returns_the_cards()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var party = await CreateAsync(admin, new("Listede Görünür", PartyKind.Company));

        var all = await admin.GetFromJsonAsync<List<PartyListItem>>("/api/parties", Ct);

        Assert.Contains(all!, p => p.Id == party.Id);
    }

    [Fact]
    public async Task Viewing_needs_the_view_permission_and_changing_needs_the_manage_permission()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (_, viewer) = await factory.SignedInWithAsync(admin, "cari.gorur", PartiesPermissions.PartiesView);
        var (_, manager) = await factory.SignedInWithAsync(admin, "cari.yoneten", PartiesPermissions.PartiesView, PartiesPermissions.PartiesManage);
        var (_, nobody) = await factory.SignedInWithAsync(admin, "cari.hicbir");
        using var viewerClient = viewer;
        using var managerClient = manager;
        using var nobodyClient = nobody;
        var request = new SavePartyRequest("İzin Denemesi", PartyKind.Company);

        using var viewerList = await viewer.GetAsync("/api/parties?q=abc", Ct);
        using var viewerCreate = await viewer.PostAsJsonAsync("/api/parties", request, Ct);
        using var managerCreate = await manager.PostAsJsonAsync("/api/parties", request, Ct);
        using var nobodyList = await nobody.GetAsync("/api/parties?q=abc", Ct);

        Assert.Equal(HttpStatusCode.OK, viewerList.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, viewerCreate.StatusCode);
        Assert.Equal(HttpStatusCode.Created, managerCreate.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, nobodyList.StatusCode);
    }

    /// <summary>The window sends its form again after a lost answer: it finds the card it made, as it stands by now, and takes no other code.</summary>
    [Fact]
    public async Task A_form_sent_again_with_its_key_answers_the_card_it_made()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (_, viewer) = await factory.SignedInWithAsync(admin, "cari.tekrar", PartiesPermissions.PartiesView);
        using var viewerClient = viewer;
        var form = new SavePartyRequest("Yanıtı Kaybolan", PartyKind.Company, ValidVkn, IsCustomer: true, IdempotencyKey: NewKey());
        var made = await CreateAsync(admin, form);
        using var changed = await admin.PutAsJsonAsync($"/api/parties/{made.Id}", form with { Title = "Sonradan Değişen", RowVersion = made.RowVersion }, Ct);
        var stands = await changed.Content.ReadFromJsonAsync<PartySummary>(Ct);

        using var again = await admin.PostAsJsonAsync("/api/parties", form, Ct);
        using var refused = await viewer.PostAsJsonAsync("/api/parties", form, Ct);

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(stands, await again.Content.ReadFromJsonAsync<PartySummary>(Ct));
        Assert.Equal(("Sonradan Değişen", made.Code), (stands!.Title, stands.Code));
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);

        var next = await CreateAsync(admin, form with { IdempotencyKey = NewKey() });
        Assert.NotEqual(made.Id, next.Id);
        Assert.Equal(Number(made) + 1, Number(next));
    }

    [Fact]
    public async Task The_same_form_sent_many_times_at_once_makes_one_card()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var form = new SavePartyRequest("Aynı Anda Gönderilen", PartyKind.Company, IdempotencyKey: NewKey());

        var answers = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => admin.PostAsJsonAsync("/api/parties", form, Ct)));
        var cards = await Task.WhenAll(answers.Select(a => a.Content.ReadFromJsonAsync<PartySummary>(Ct)));

        Assert.Single(answers, a => a.StatusCode == HttpStatusCode.Created);
        Assert.Equal(5, answers.Count(a => a.StatusCode == HttpStatusCode.OK));
        Assert.Single(cards.Distinct());
        Assert.Single(await SearchAsync(admin, form.Title));
    }

    /// <summary>The Excel import and older callers send no key: each form is a card of its own, as before.</summary>
    [Fact]
    public async Task Without_a_key_the_same_form_makes_another_card()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var form = new SavePartyRequest("Anahtarsız", PartyKind.Company);

        Assert.NotEqual((await CreateAsync(admin, form)).Id, (await CreateAsync(admin, form)).Id);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(65)]
    public async Task A_key_that_is_blank_or_too_long_is_refused_and_an_update_does_not_look_at_it(int length)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var key = length > 64 ? new string('a', length) : new string(' ', length);
        var form = new SavePartyRequest($"Anahtar {length}", PartyKind.Company);

        using var refused = await admin.PostAsJsonAsync("/api/parties", form with { IdempotencyKey = key }, Ct);
        await BranchTests.AssertValidationAsync(refused, "idempotencyKey");

        var card = await CreateAsync(admin, form);
        using var updated = await admin.PutAsJsonAsync($"/api/parties/{card.Id}", form with { IdempotencyKey = key }, Ct);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
    }

    /// <summary>A code somebody else has is another collision: no card was made, so none is answered, and the form may go again.</summary>
    [Fact]
    public async Task A_collision_of_codes_is_not_taken_for_the_same_form()
    {
        await using var fresh = new OtomasyonApiFactory();
        using var admin = await fresh.SignedInAsAdministratorAsync();
        await using (var connection = new SqlConnection(fresh.Services.GetRequiredService<IConfiguration>().GetConnectionString("Otomasyon")))
        {
            await connection.OpenAsync(Ct);
            await using var command = connection.CreateCommand();
            command.CommandText = "ALTER SEQUENCE parties.PartyCodes RESTART WITH 1"; // that is Perakende's
            await command.ExecuteNonQueryAsync(Ct);
        }

        var form = new SavePartyRequest("Kodu Dolu", PartyKind.Company, IdempotencyKey: NewKey());
        using var failed = await admin.PostAsJsonAsync("/api/parties", form, Ct);

        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        Assert.Equal("C-000002", (await CreateAsync(admin, form)).Code);
    }

    private static string NewKey() => Guid.NewGuid().ToString("N");

    [Fact]
    public async Task Every_party_and_location_carries_the_id_of_the_one_company()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await CreateAsync(admin, new("Firma Kimliği", PartyKind.Company));
        using var branch = await admin.PostAsJsonAsync("/api/branches", new CreateBranchRequest("FIRMAKIM", "Firma kimliği", BranchType.Store), Ct);
        Assert.Equal(HttpStatusCode.Created, branch.StatusCode);

        var connectionString = factory.Services.GetRequiredService<IConfiguration>().GetConnectionString("Otomasyon");
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        var companies = await ScalarAsync(connection, "SELECT COUNT(*) FROM org.Companies");
        var strayParties = await ScalarAsync(connection, "SELECT COUNT(*) FROM parties.Parties WHERE CompanyId NOT IN (SELECT Id FROM org.Companies)");
        var strayBranches = await ScalarAsync(connection, "SELECT COUNT(*) FROM org.Branches WHERE CompanyId NOT IN (SELECT Id FROM org.Companies)");
        var parties = await ScalarAsync(connection, "SELECT COUNT(*) FROM parties.Parties");

        Assert.Equal(1, companies);
        Assert.Equal(0, strayParties);
        Assert.Equal(0, strayBranches);
        Assert.True(parties > 0);
    }

    /// <summary>
    /// The target is 300 ms. The clock of a computer that runs the other tests too says nothing about it, so the work is tested:
    /// one query, which brings only the suggestions, not the thousands of cards that match. The time is in the test's output.
    /// </summary>
    [Fact]
    public async Task Suggestions_among_thousands_of_cards_take_one_query_that_brings_only_them()
    {
        await using var own = new OtomasyonApiFactory();
        using var admin = await own.SignedInAsAdministratorAsync();
        var connectionString = own.Services.GetRequiredService<IConfiguration>().GetConnectionString("Otomasyon");
        await using (var connection = new SqlConnection(connectionString))
        {
            await connection.OpenAsync(Ct);
            await using var insert = connection.CreateCommand();
            insert.CommandText =
                "INSERT INTO parties.Parties (Id, CompanyId, Code, Title, TitleSearchKey, Kind, IsCustomer, IsSupplier, IsActive, CreatedAt) " +
                "SELECT NEWID(), (SELECT TOP 1 Id FROM org.Companies), 'C-' + RIGHT('00000' + CAST(n AS varchar(10)), 6), " +
                "'Cari ' + CAST(n AS varchar(10)) + ' Rulman Dagitim', 'CARI ' + CAST(n AS varchar(10)) + ' RULMAN DAGITIM', 1, 1, 0, 1, SYSDATETIMEOFFSET() " +
                "FROM (SELECT TOP 5000 1 + ROW_NUMBER() OVER (ORDER BY a.object_id) AS n FROM sys.all_objects a CROSS JOIN sys.all_objects b) t";
            await insert.ExecuteNonQueryAsync(Ct);
        }

        await SearchAsync(admin, "rulman"); // warms the host up
        using var work = new CommandCounter(own, "PartiesDbContext");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var found = await SearchAsync(admin, "rulm");
        TestContext.Current.TestOutputHelper?.WriteLine($"The search took {watch.ElapsedMilliseconds} ms (target 300 ms on a computer at rest).");

        Assert.Equal(20, found.Count);
        Assert.Equal(1, work.Count);
        Assert.InRange(work.Rows, 20, 21);
    }

    [Fact]
    public async Task The_code_sequence_does_not_cache_numbers_so_a_restart_leaves_no_jump()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var connectionString = factory.Services.GetRequiredService<IConfiguration>().GetConnectionString("Otomasyon");
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(Ct);

        var cached = await ScalarAsync(connection, "SELECT CAST(is_cached AS int) FROM sys.sequences WHERE name = 'PartyCodes' AND SCHEMA_NAME(schema_id) = 'parties'");

        Assert.Equal(0, cached);
    }

    private static async Task<int> ScalarAsync(SqlConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (int)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static int Number(PartySummary party) => int.Parse(party.Code[2..], System.Globalization.CultureInfo.InvariantCulture);

    private static async Task<List<PartyListItem>> SearchAsync(HttpClient client, string text) =>
        (await client.GetFromJsonAsync<List<PartyListItem>>($"/api/parties?q={Uri.EscapeDataString(text)}", Ct))!;

    private static async Task<PartySummary> CreateAsync(HttpClient admin, SavePartyRequest request)
    {
        using var response = await admin.PostAsJsonAsync("/api/parties", request, Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<PartySummary>(Ct))!;
    }
}

using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Crm.Quotes.Pdf;
using Otomasyon.Modules.Crm.Tests;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using static Otomasyon.IntegrationTests.QuoteTestData;

namespace Otomasyon.IntegrationTests;

/// <summary>The API with a maker of PDFs that fails when a test says so.</summary>
public sealed class QuotePdfApiFactory : OtomasyonApiFactory
{
    internal bool Broken { get; set; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services => services.Replace(ServiceDescriptor.Singleton<IQuotePdf>(new Breakable(this))));
    }

    private sealed class Breakable(QuotePdfApiFactory factory) : IQuotePdf
    {
        private readonly QuotePdf pdf = new(Microsoft.Extensions.Logging.Abstractions.NullLogger<QuotePdf>.Instance);

        public Task<byte[]> RenderAsync(QuotePdfModel quote, CancellationToken cancellationToken) =>
            factory.Broken ? throw new InvalidOperationException("The test breaks it.") : pdf.RenderAsync(quote, cancellationToken);
    }
}

/// <summary>The PDF of a revision and Teklif Ayarları through the API (CRM-06). All names and numbers are invented.</summary>
public sealed class QuotePdfApiTests(QuotePdfApiFactory factory) : IClassFixture<QuotePdfApiFactory>
{
    private const string Settings = $"{Quotes}/settings";
    private const string Address = "Uydurma Sok. No: 7, Örnekköy";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Pdf(QuoteDetail quote, int no = 1) => $"{Quotes}/{quote.Id}/revisions/{no}/pdf";

    [Fact]
    public async Task What_was_sent_is_what_is_kept_whatever_changes_afterwards()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (party, draft) = await DraftAsync(admin);
        var before = await FileAsync(admin, draft);
        var sent = await admin.SentAsync(draft);
        var first = await FileAsync(admin, sent);

        Assert.Equal(("TK-", "-R1-taslak.pdf"), (before.Name[..3], before.Name[^14..]));
        Assert.Contains(QuotePdf.DraftMark, PdfText.All(before.Content), StringComparison.Ordinal);
        Assert.Equal($"{sent.Code}-R1.pdf", first.Name);
        var text = PdfText.All(first.Content);
        Assert.Contains($"{sent.Code} / R1", text, StringComparison.Ordinal);
        Assert.Contains(Address, text, StringComparison.Ordinal);
        Assert.Contains("Özel imalat burç", text, StringComparison.Ordinal);
        Assert.Contains(sent.CreatedByName!, text, StringComparison.Ordinal);
        Assert.DoesNotContain(QuotePdf.DraftMark, text, StringComparison.Ordinal);
        Assert.DoesNotContain("YALNIZ-BİZE", text, StringComparison.Ordinal);

        await SaveAsync(admin, (await SettingsAsync(admin)) with { GeneralTerms = "Sonradan yazılan koşul", BankDetails = "Örnek Banka 1" });
        using var moved = await admin.PutAsJsonAsync($"/api/parties/{party}", new SavePartyRequest("Başka Unvan", PartyKind.Company, Address: "Yeni adres", IsCustomer: true), Ct);
        moved.EnsureSuccessStatusCode();
        await ChangeCompanyAsync(admin, c => c with { Name = "Yeni Firma Adı", Phone = "0200 111 11 11" });

        Assert.Equal(first.Content, (await FileAsync(admin, sent)).Content);
        var revised = await admin.DoneAsync(sent, "revisions", sent.RowVersion);
        var next = PdfText.All((await FileAsync(admin, revised, 2)).Content);
        Assert.All(new[] { "Sonradan yazılan koşul", "Örnek Banka 1", "Yeni adres", "Yeni Firma Adı", "0200 111 11 11", $"{sent.Code} / R2", QuotePdf.DraftMark }, said => Assert.Contains(said, next, StringComparison.Ordinal));
        Assert.Equal(first.Content, (await FileAsync(admin, revised)).Content);
    }

    [Fact]
    public async Task Without_its_PDF_a_quote_is_not_sent()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (_, draft) = await DraftAsync(admin);
        factory.Broken = true;
        try
        {
            using var refused = await admin.ActAsync(draft, "send", draft.Current.RowVersion);
            using var opened = await admin.GetAsync(Pdf(draft), Ct);
            Assert.Equal((HttpStatusCode.Conflict, QuotePdfs.NotSentMessage), (refused.StatusCode, await DetailAsync(refused)));
            Assert.Equal((HttpStatusCode.Conflict, QuotePdfs.NotMadeMessage), (opened.StatusCode, await DetailAsync(opened)));
        }
        finally
        {
            factory.Broken = false;
        }

        Assert.Equivalent(draft, await admin.QuoteAsync(draft.Id), strict: true);
        Assert.Equal(0, await KeptAsync(draft));

        // The same request again, as the button sends it.
        var sent = await admin.SentAsync(draft);
        Assert.Equal((QuoteStatus.Sent, 1), (sent.Status, await KeptAsync(sent)));
    }

    [Fact]
    public async Task Of_two_sendings_at_once_one_file_is_kept()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (_, draft) = await DraftAsync(admin);

        var answers = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => admin.ActAsync(draft, "send", draft.Current.RowVersion)));

        // The same user with the same version: the press came twice, and the second is answered like the first.
        Assert.All(answers, answer => Assert.Equal(HttpStatusCode.OK, answer.StatusCode));
        Assert.Equal(1, await KeptAsync(draft));
    }

    [Fact]
    public async Task Of_two_users_who_send_at_once_one_sends()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        using var other = await SignedInAsync(admin, CrmPermissions.QuotesView, CrmPermissions.QuotesManage);
        var (_, draft) = await DraftAsync(admin);

        var answers = await Task.WhenAll(new[] { admin, other }.Select(user => user.ActAsync(draft, "send", draft.Current.RowVersion)));

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], answers.Select(answer => answer.StatusCode).Order());
        Assert.Equal(1, await KeptAsync(draft));
    }

    [Fact]
    public async Task The_database_refuses_a_change_of_a_kept_file()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var sent = await admin.SentAsync((await DraftAsync(admin)).Quote);
        var file = await FileAsync(admin, sent);
        var ofQuote = $"WHERE RevisionId = (SELECT Id FROM crm.QuoteRevisions WHERE QuoteId = '{sent.Id}')";

        foreach (var sql in new[]
        {
            $"UPDATE crm.QuoteFiles SET Content = 0x00 {ofQuote}", $"DELETE crm.QuoteFiles {ofQuote}", $"INSERT crm.QuoteFiles SELECT * FROM crm.QuoteFiles {ofQuote}",
        })
        {
            await Assert.ThrowsAsync<SqlException>(() => ReportingModuleTests.ScalarAsync(factory, sql + "; SELECT 1"));
        }

        Assert.Equal(file.Content, (await FileAsync(admin, sent)).Content);
    }

    /// <summary>The PDF carries the address of the customer: seeing quotes alone does not open it, sending needs no more than writing quotes (S75).</summary>
    [Fact]
    public async Task The_file_takes_the_right_to_quotes_and_to_the_details_of_a_party()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (_, draft) = await DraftAsync(admin);
        using var writer = await SignedInAsync(admin, CrmPermissions.QuotesView, CrmPermissions.QuotesManage);
        var sent = await writer.SentAsync(draft);

        foreach (var (rights, status) in new (string[], HttpStatusCode)[]
        {
            ([CrmPermissions.QuotesView], HttpStatusCode.Forbidden),
            ([CrmPermissions.QuotesManage, PartiesPermissions.PartiesDetails], HttpStatusCode.Forbidden),
            ([CrmPermissions.QuotesView, PartiesPermissions.PartiesView], HttpStatusCode.Forbidden),
            ([CrmPermissions.QuotesView, PartiesPermissions.PartiesDetails], HttpStatusCode.OK),
            ([CrmPermissions.QuotesView, PartiesPermissions.PartiesManage], HttpStatusCode.OK),
        })
        {
            using var user = await SignedInAsync(admin, rights);
            using var answer = await user.GetAsync(Pdf(sent), Ct);
            Assert.Equal(status, answer.StatusCode);
        }

        using var refused = await writer.GetAsync(Pdf(sent), Ct);
        Assert.Contains("yetkisi gerekir", (await StockOperationTestData.ProblemAsync(refused)).GetProperty("title").GetString(), StringComparison.Ordinal);
        using var stranger = factory.CreateClient();
        using var nobody = await stranger.GetAsync(Pdf(sent), Ct);
        using var unknown = await admin.GetAsync(Pdf(sent, 2), Ct);
        using var other = await admin.GetAsync(Pdf(sent with { Id = Guid.NewGuid() }), Ct);
        Assert.Equal((HttpStatusCode.Unauthorized, HttpStatusCode.NotFound, HttpStatusCode.NotFound), (nobody.StatusCode, unknown.StatusCode, other.StatusCode));
    }

    [Fact]
    public async Task The_answer_is_a_download_nobody_keeps()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var sent = await admin.SentAsync((await DraftAsync(admin)).Quote);

        using var answer = await admin.GetAsync(Pdf(sent), Ct);

        Assert.Equal("application/pdf", answer.Content.Headers.ContentType!.ToString());
        Assert.Equal(("attachment", $"{sent.Code}-R1.pdf"), (answer.Content.Headers.ContentDisposition!.DispositionType, answer.Content.Headers.ContentDisposition.FileNameStar));
        Assert.True(answer.Headers.CacheControl!.NoStore);
        Assert.Equal("nosniff", Assert.Single(answer.Headers.GetValues("X-Content-Type-Options")));
        Assert.Contains("default-src 'none'", Assert.Single(answer.Headers.GetValues("Content-Security-Policy")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_revision_sent_before_files_were_kept_says_so()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (_, draft) = await DraftAsync(admin);
        await MarkSentAsync(factory, draft.Id);

        using var answer = await admin.GetAsync(Pdf(draft), Ct);

        Assert.Equal((HttpStatusCode.Conflict, QuotePdfs.NotKeptMessage), (answer.StatusCode, await DetailAsync(answer)));
    }

    /// <summary>The logo of the company is printed; one of which only the header is right leaves the name alone.</summary>
    [Fact]
    public async Task The_logo_is_printed_and_a_broken_one_does_not_stop_the_quote()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var whole = await File.ReadAllBytesAsync(Path.Combine(RepoFiles.Root, "src", "Web", "Otomasyon.Web.Client", "wwwroot", "icon-192.png"), Ct);
        foreach (var (logo, pictures) in new[] { (whole, 1), (Pictures.Png(60, 20), 0), (Pictures.Jpeg(60, 20), 0) })
        {
            using var saved = await admin.PutAsJsonAsync("/api/company/logo", new SaveCompanyLogoRequest(logo, await LogoHashAsync()), Ct);
            saved.EnsureSuccessStatusCode();

            var sent = await admin.SentAsync((await DraftAsync(admin)).Quote);

            Assert.Equal(pictures, PdfText.Pictures((await FileAsync(admin, sent)).Content));
        }

        using var removed = await admin.DeleteAsync($"/api/company/logo/{await LogoHashAsync()}", Ct);
        removed.EnsureSuccessStatusCode();

        async Task<string?> LogoHashAsync() => (await admin.GetFromJsonAsync<CompanyDetails>("/api/company", Ct))!.Logo?.Hash;
    }

    // ---- Teklif Ayarları

    [Fact]
    public async Task The_settings_are_saved_as_a_whole_and_new_quotes_start_with_them()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        using var manager = await SignedInAsync(admin, CrmPermissions.QuoteSettingsManage);
        var before = await SettingsAsync(manager);

        var saved = await SaveAsync(manager, new SaveQuoteSettingsRequest(30, 10.5m, "  Peşin ", "", "Birinci\nİkinci", "Örnek Banka\nTR00 0000", before.RowVersion));

        Assert.Equal((30, 10.5m, "Peşin", null, "Birinci\nİkinci", "Örnek Banka\nTR00 0000"),
            (saved.ValidityDays, saved.VatRate, saved.PaymentTerms, saved.DeliveryTerms, saved.GeneralTerms, saved.BankDetails));
        Assert.NotNull(saved.ChangedAt);
        Assert.NotNull(saved.ChangedByName);
        Assert.Equal(saved, await SettingsAsync(manager));
        Assert.Equal(new QuoteDefaults(30, 10.5m, "Peşin", null), await admin.GetFromJsonAsync<QuoteDefaults>($"{Quotes}/defaults", Ct));

        // The window that was open all the while.
        using var stale = await manager.PutAsJsonAsync(Settings, new SaveQuoteSettingsRequest(5, 1, RowVersion: before.RowVersion), Ct);
        await StaleEditTests.AssertStaleAsync(stale, "Teklif ayarları");
        Assert.Equal(saved, await SettingsAsync(manager));
    }

    /// <summary>Another save stands between reading the row and writing it, where comparing the versions alone sees nothing.</summary>
    [Fact]
    public async Task Of_two_saves_at_once_the_later_one_is_refused()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var before = await SettingsAsync(admin);
        await using var connection = new SqlConnection(factory.DatabaseConnection);
        await connection.OpenAsync(Ct);
        await using var first = (SqlTransaction)await connection.BeginTransactionAsync(Ct);
        await SqlAsync("UPDATE crm.QuoteSettings SET ValidityDays = 77; SELECT 1");

        var second = admin.PutAsJsonAsync(Settings, new SaveQuoteSettingsRequest(5, 1, RowVersion: before.RowVersion), Ct);
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (await SqlAsync("SELECT COUNT(*) FROM sys.dm_exec_requests WHERE blocking_session_id = @@SPID") == 0)
        {
            Assert.False(second.IsCompleted, "The save did not wait for the other one.");
            Assert.True(DateTime.UtcNow < deadline, "The save never reached the row.");
            await Task.Delay(50, Ct);
        }

        await first.CommitAsync(Ct);
        using var refused = await second;
        await StaleEditTests.AssertStaleAsync(refused, "Teklif ayarları");
        Assert.Equal(77, (await SettingsAsync(admin)).ValidityDays);

        async Task<int> SqlAsync(string sql)
        {
            await using var command = new SqlCommand(sql, connection, first);
            return (int)(await command.ExecuteScalarAsync(Ct))!;
        }
    }

    [Theory]
    [InlineData("validityDays", -1, 20, 1)]
    [InlineData("validityDays", 366, 20, 1)]
    [InlineData("vatRate", 15, 100.5, 1)]
    [InlineData("vatRate", 15, 1.234, 1)]
    [InlineData("paymentTerms", 15, 20, 501)]
    public async Task What_is_wrong_is_refused_at_its_field_by_saving_and_by_the_sample(string field, int days, double rate, int length)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var before = await SettingsAsync(admin);
        var wrong = new SaveQuoteSettingsRequest(days, (decimal)rate, new string('x', length), RowVersion: before.RowVersion);

        using var saved = await admin.PutAsJsonAsync(Settings, wrong, Ct);
        using var sample = await admin.PostAsJsonAsync($"{Settings}/sample", wrong, Ct);

        Assert.Equal((field, field), ((await StockOperationTestData.FieldErrorAsync(saved)).Field, (await StockOperationTestData.FieldErrorAsync(sample)).Field));
        Assert.Equal(before, await SettingsAsync(admin));
    }

    [Fact]
    public async Task The_sample_shows_what_is_typed_and_saves_nothing()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var before = await SettingsAsync(admin);

        using var answer = await admin.PostAsJsonAsync($"{Settings}/sample", new SaveQuoteSettingsRequest(7, 20, GeneralTerms: "Yazılmakta olan koşul", BankDetails: "Denenen banka"), Ct);

        var text = PdfText.All(await answer.Content.ReadAsByteArrayAsync(Ct));
        Assert.All(new[] { "Yazılmakta olan koşul", "Denenen banka", QuotePdf.DraftMark, "Örnek Müşteri A.Ş." }, said => Assert.Contains(said, text, StringComparison.Ordinal));
        Assert.Equal(before, await SettingsAsync(admin));
    }

    [Fact]
    public async Task The_settings_have_a_right_of_their_own_which_the_branch_manager_starts_with()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        using var writer = await SignedInAsync(admin, CrmPermissions.QuotesView, CrmPermissions.QuotesManage);
        var roles = (await admin.GetFromJsonAsync<List<RoleSummary>>("/api/roles", Ct))!;

        Assert.Equal(HttpStatusCode.Forbidden, (await writer.GetAsync(Settings, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await writer.PutAsJsonAsync(Settings, new SaveQuoteSettingsRequest(1, 1), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await writer.PostAsJsonAsync($"{Settings}/sample", new SaveQuoteSettingsRequest(1, 1), Ct)).StatusCode);
        Assert.Equal(
            new[] { StartingRoles.Administrator, StartingRoles.BranchManager }.Order(StringComparer.Ordinal),
            roles.Where(r => r.Permissions.Any(g => g.Key == CrmPermissions.QuoteSettingsManage)).Select(r => r.Name).Order(StringComparer.Ordinal));
    }

    // ---- what the tests share

    private static async Task<(Guid Party, QuoteDetail Quote)> DraftAsync(HttpClient admin)
    {
        var party = await admin.PostAsync<PartySummary>(
            "/api/parties", new SavePartyRequest("Deneme " + Guid.NewGuid().ToString("N")[..8], PartyKind.Company, Address: Address, IsCustomer: true));
        var form = Form(party.Id, Text((await admin.CreateUnitAsync()).Id)) with { InternalNote = "YALNIZ-BİZE" };
        return (party.Id, await admin.CreateQuoteAsync(form));
    }

    private static async Task<(string Name, byte[] Content)> FileAsync(HttpClient client, QuoteDetail quote, int no = 1)
    {
        using var answer = await client.GetAsync(Pdf(quote, no), Ct);
        Assert.True(answer.StatusCode == HttpStatusCode.OK, await answer.Content.ReadAsStringAsync(Ct));
        return (answer.Content.Headers.ContentDisposition!.FileNameStar!, await answer.Content.ReadAsByteArrayAsync(Ct));
    }

    private Task<int> KeptAsync(QuoteDetail quote) => ReportingModuleTests.ScalarAsync(
        factory, $"SELECT COUNT(*) FROM crm.QuoteFiles f JOIN crm.QuoteRevisions r ON r.Id = f.RevisionId WHERE r.QuoteId = '{quote.Id}'");

    private static async Task<string?> DetailAsync(HttpResponseMessage response) => (await StockOperationTestData.ProblemAsync(response)).GetProperty("detail").GetString();

    private static async Task<QuoteSettingsInfo> SettingsAsync(HttpClient client) => (await client.GetFromJsonAsync<QuoteSettingsInfo>(Settings, Ct))!;

    private static Task SaveAsync(HttpClient client, QuoteSettingsInfo settings) => SaveAsync(client, new SaveQuoteSettingsRequest(
        settings.ValidityDays, settings.VatRate, settings.PaymentTerms, settings.DeliveryTerms, settings.GeneralTerms, settings.BankDetails, settings.RowVersion));

    private static async Task<QuoteSettingsInfo> SaveAsync(HttpClient client, SaveQuoteSettingsRequest request)
    {
        using var response = await client.PutAsJsonAsync(Settings, request, Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<QuoteSettingsInfo>(Ct))!;
    }

    private static async Task ChangeCompanyAsync(HttpClient client, Func<SaveCompanyRequest, SaveCompanyRequest> change)
    {
        var now = (await client.GetFromJsonAsync<CompanyDetails>("/api/company", Ct))!;
        using var saved = await client.PutAsJsonAsync("/api/company", change(new(now.Name, RowVersion: now.RowVersion)), Ct);
        saved.EnsureSuccessStatusCode();
    }

    private async Task<HttpClient> SignedInAsync(HttpClient admin, params string[] permissions) =>
        (await factory.SignedInWithAsync(admin, "teklif." + Guid.NewGuid().ToString("N")[..8], permissions)).Client;
}

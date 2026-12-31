using System.Net.Http.Json;
using Otomasyon.Modules.Parties.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>The "Aday" column of the Cariler template (CRM-02): what each pair of "Müşteri mi" and "Aday" makes of a card.</summary>
public sealed class ExcelPartyCandidateTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const string Both = "Bir cari aynı anda hem müşteri hem aday müşteri olamaz.";
    private const string Again = "Müşteri olmuş bir cari yeniden aday müşteri yapılamaz.";

    private static readonly string[] Headers = ["Kod", "Unvan", "Müşteri mi", "Aday"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>M: customer, A: candidate, –: neither, empty: a new card; then the two cells, and the state after or the refusal.</summary>
    [Theory]
    [InlineData("M", "", "", "M")]
    [InlineData("M", "", "Hayır", "M")]
    [InlineData("M", "Evet", "Hayır", "M")]
    [InlineData("M", "Hayır", "", "-")]
    [InlineData("M", "", "Evet", Again)]
    [InlineData("M", "Hayır", "Evet", Again)]
    [InlineData("M", "Evet", "Evet", Again)]
    [InlineData("A", "", "", "A")]
    [InlineData("A", "Hayır", "", "A")]
    [InlineData("A", "", "Evet", "A")]
    [InlineData("A", "Hayır", "Evet", "A")]
    [InlineData("A", "Evet", "", "M")]
    [InlineData("A", "Evet", "Hayır", "M")]
    [InlineData("A", "Evet", "Evet", Both)]
    [InlineData("A", "", "Hayır", "-")]
    [InlineData("A", "Hayır", "Hayır", "-")]
    [InlineData("-", "", "Evet", "A")]
    [InlineData("-", "Evet", "Evet", Both)]
    [InlineData("-", "", "", "-")]
    [InlineData("", "", "Evet", "A")]
    [InlineData("", "Hayır", "Evet", "A")]
    [InlineData("", "Evet", "", "M")]
    [InlineData("", "", "", "-")]
    [InlineData("", "Evet", "Evet", Both)]
    public async Task Each_pair_of_cells(string from, string customer, string candidate, string expected)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var title = CatalogTestData.NewName("Exceladay");
        var card = from.Length == 0 ? null : await CardAsync(admin, title, from);
        var file = ExcelTestData.Xlsx(Headers, [card?.Code ?? "", title, customer, candidate]);

        var dry = await admin.TryAsync("cariler", file, "&mode=update");

        if (expected.Length > 1)
        {
            var issue = Assert.Single(dry.Issues);
            Assert.Equal((1, "Aday", expected), (dry.Invalid, issue.Column, issue.Message));
            return;
        }

        Assert.Equal((0, card is null ? 1 : 0, from == expected ? 1 : 0), (dry.Invalid, dry.Created, dry.Unchanged));
        await admin.ImportAsync("cariler", file, "&mode=update");
        Assert.Equal(expected, StateOf(await FindAsync(admin, title)));
    }

    /// <summary>A first file takes "Müşteri" off the card, a second one still cannot make it a candidate.</summary>
    [Fact]
    public async Task Two_files_do_not_make_a_customer_a_candidate_either()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var card = await CardAsync(admin, CatalogTestData.NewName("Exceladay"), "M");
        await admin.ImportAsync("cariler", ExcelTestData.Xlsx(Headers, [card.Code, "", "Hayır", ""]), "&mode=update");

        var report = await admin.TryAsync("cariler", ExcelTestData.Xlsx(Headers, [card.Code, "", "", "Evet"]), "&mode=update");

        var issue = Assert.Single(report.Issues);
        Assert.Equal((1, "Aday", Again), (report.Invalid, issue.Column, issue.Message));
    }

    /// <summary>A file from before the column: a candidate stays one through any other change.</summary>
    [Fact]
    public async Task An_old_file_without_the_column_is_read_and_leaves_the_state()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var title = CatalogTestData.NewName("Exceladay");
        var (kept, made) = (await CardAsync(admin, title + " 1", "A"), await CardAsync(admin, title + " 2", "A"));
        var file = ExcelTestData.Xlsx(["Kod", "Unvan", "Müşteri mi", "Telefon"], [kept.Code, "", "Hayır", "0216 1"], [made.Code, "", "Evet", ""], ["", title + " 3", "Evet", ""]);

        var report = await admin.ImportAsync("cariler", file, "&mode=update");

        Assert.Equal((2, 1), (report.Updated, report.Created));
        Assert.Equal(("A", "M", "M"), (StateOf(await FindAsync(admin, title + " 1")), StateOf(await FindAsync(admin, title + " 2")), StateOf(await FindAsync(admin, title + " 3"))));
    }

    [Fact]
    public async Task A_word_that_is_no_answer_is_an_error_in_its_own_column()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        var report = await admin.TryAsync("cariler", ExcelTestData.Xlsx(Headers, ["", "Belki Aday", "", "Belki"]));

        Assert.Equal("Aday", Assert.Single(report.Issues).Column);
    }

    [Fact]
    public async Task Perakende_is_no_candidate_from_a_file_either()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var retail = (await admin.GetFromJsonAsync<PartyListItem>("/api/parties/retail", Ct))!;

        var report = await admin.TryAsync("cariler", ExcelTestData.Xlsx(Headers, [retail.Code, "", "Hayır", "Evet"]), "&mode=update");

        var issue = Assert.Single(report.Issues);
        Assert.Equal(("Aday", "Perakende carisi aday müşteri yapılamaz."), (issue.Column, issue.Message));
    }

    /// <summary>The file says Evet or Hayır for every state, follows the screen's filter, and comes back unchanged.</summary>
    [Fact]
    public async Task The_exported_file_names_the_candidates_and_comes_back_unchanged()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var title = CatalogTestData.NewName("Exceladay");
        foreach (var state in new[] { "A", "M", "-" })
        {
            await CardAsync(admin, $"{title} {state}", state);
        }

        var url = $"/api/excel/exports/cariler?q={Uri.EscapeDataString(title)}";
        var file = await admin.GetByteArrayAsync(url, Ct);
        var only = ExcelTestData.ReadSheet(await admin.GetByteArrayAsync(url + "&role=candidate", Ct));
        var back = await admin.TryAsync("cariler", file, "&mode=update");

        var sheet = ExcelTestData.ReadSheet(file);
        var (name, aday) = (Array.IndexOf(sheet[0], "Unvan"), Array.IndexOf(sheet[0], "Aday"));
        Assert.Equal(
            new Dictionary<string, string> { [$"{title} A"] = "Evet", [$"{title} M"] = "Hayır", [$"{title} -"] = "Hayır" },
            sheet.Skip(1).ToDictionary(row => row[name], row => row[aday]));
        Assert.Equal([$"{title} A"], only.Skip(1).Select(row => row[name]));
        Assert.Equal((3, 0, 0, 0), (back.Unchanged, back.Created, back.Updated, back.Invalid));
    }

    private static Task<PartySummary> CardAsync(HttpClient admin, string title, string state) =>
        admin.PostAsync<PartySummary>("/api/parties", new SavePartyRequest(title, PartyKind.Company, IsCustomer: state == "M", IsCandidate: state == "A"));

    private static async Task<PartyListItem> FindAsync(HttpClient admin, string title) =>
        Assert.Single((await admin.GetFromJsonAsync<List<PartyListItem>>($"/api/parties?q={Uri.EscapeDataString(title)}", Ct))!);

    private static string StateOf(PartyListItem card) => card.IsCandidate ? "A" : card.IsCustomer ? "M" : "-";
}

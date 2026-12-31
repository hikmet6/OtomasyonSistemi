using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>The card exception and equivalence group templates (issue 13, step 10).</summary>
public sealed class ExcelEquivalenceExceptionImportTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static readonly string[] OverrideHeaders =
        ["Kart A İç kod", "Kart A Marka", "Kart A Tam kod", "Kart B İç kod", "Kart B Marka", "Kart B Tam kod", "Tür", "Not"];

    private static readonly string[] GroupHeaders = ["Grup adı", "Üye (İç kod)", "Not"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Exceptions_name_cards_either_way_and_a_pair_comes_once_in_either_order()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var a = await admin.CreateProductAsync(setup.ProductRequest("6204"));
        var b = await admin.CreateProductAsync(setup.ProductRequest("6204 ZZ"));
        var c = await admin.CreateProductAsync(setup.ProductRequest("6204 2RS"));
        var version = await factory.VersionAsync();

        var refused = await admin.ImportAsync("kart-istisnalari", ExcelTestData.Xlsx(OverrideHeaders,
            [a.InternalCode, "", "", "", setup.Brand.Name, "6204 ZZ", "Eş yap", "Kapak farkı önemsiz"],
            [b.InternalCode, "", "", a.InternalCode, "", "", "Eş yapma", ""],
            [a.InternalCode, "", "", "YOK-000001", "", "", "Eş yap", ""],
            [a.InternalCode, "", "", a.InternalCode, "", "", "Eş yap", ""],
            [a.InternalCode, "", "", c.InternalCode, "", "", "", ""],
            [a.InternalCode, "", "", c.InternalCode, "", "", "Belki", ""]));

        Assert.Equal(5, refused.Invalid);
        Assert.Contains(refused.Issues, i => i.Row == 3 && i.Message.StartsWith("2. satırla aynı", StringComparison.Ordinal));
        Assert.Contains(refused.Issues, i => i.Row == 4 && i.Column == "Kart B İç kod" && i.Message.StartsWith("Kart bulunamadı", StringComparison.Ordinal));
        Assert.Contains(refused.Issues, i => i.Row == 5 && i.Message == "Bir kart kendisiyle istisna olamaz.");
        Assert.Contains(refused.Issues, i => i.Row == 6 && i.Column == "Tür");
        Assert.Contains(refused.Issues, i => i.Row == 7 && i.Column == "Tür");

        var written = await admin.ImportAsync("kart-istisnalari", ExcelTestData.Xlsx(OverrideHeaders,
            [a.InternalCode, "", "", "", setup.Brand.Name, "6204 ZZ", "Eş yap", "Kapak farkı önemsiz"],
            ["", setup.Brand.Name, "6204", c.InternalCode, "", "", "Koşullu", ""]));
        Assert.Equal(2, written.Created);
        Assert.Equal(version, await factory.VersionAsync());

        var update = await admin.ImportAsync("kart-istisnalari", ExcelTestData.Xlsx(OverrideHeaders, [b.InternalCode, "", "", a.InternalCode, "", "", "Eş yapma", ""]), "&mode=update");
        Assert.Equal(1, update.Updated);
        var pairs = (await admin.GetFromJsonAsync<List<EquivalenceOverrideSummary>>($"/api/equivalence/overrides?productId={a.Id}", Ct))!;
        Assert.Equal(2, pairs.Count);
        Assert.Contains(pairs, p => p.Kind == EquivalenceOverrideKind.NotEquivalent && p.Note == "Kapak farkı önemsiz");
        Assert.Contains(pairs, p => p.Kind == EquivalenceOverrideKind.Conditional);
    }

    [Fact]
    public async Task An_exception_finds_a_belt_by_another_spelling_of_its_code()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        using (var load = await admin.PostAsync("/api/belt-profiles/load-defaults", null, Ct))
        {
            Assert.True(load.IsSuccessStatusCode);
        }

        var setup = await admin.CreateSetupAsync();
        var belts = await admin.CreateCategoryAsync(scheme: CodeScheme.Belt);
        var a = await admin.CreateProductAsync(setup.ProductRequest("SPC5300") with { CategoryId = belts.Id });
        var b = await admin.CreateProductAsync(setup.ProductRequest("SPB 2000 Lw") with { CategoryId = belts.Id });

        var report = await admin.ImportAsync("kart-istisnalari", ExcelTestData.Xlsx(OverrideHeaders,
            ["", setup.Brand.Name, "SPC 5300 Lw", "", setup.Brand.Name, "SPB2000", "Koşullu", ""]));
        var listed = await admin.GetFromJsonAsync<List<EquivalenceOverrideSummary>>($"/api/equivalence/overrides?productId={a.Id}", Ct);

        Assert.True(report.Committed, report.Describe());
        Assert.Equal(new[] { a.Id, b.Id }.Order(), Assert.Single(listed!).Then(o => new[] { o.ProductA.Id, o.ProductB.Id }).Order());
    }

    [Fact]
    public async Task Groups_open_at_their_first_row_and_members_are_only_added()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var grease = await admin.PostAsync<CategorySummary>(
            "/api/categories", new SaveCategoryRequest(CatalogTestData.NewName("Gres"), CatalogTestData.NewPrefix(), EquivalenceMode: EquivalenceMode.Manual));
        var setup = (await admin.CreateSetupAsync()) with { Category = grease };
        var lgmt = await admin.CreateProductAsync(setup.ProductRequest("LGMT 2"));
        var alvania = await admin.CreateProductAsync(setup.ProductRequest("ALVANIA EP2"));
        var mobil = await admin.CreateProductAsync(setup.ProductRequest("MOBILUX EP2"));
        var bearing = await admin.CreateProductAsync((await admin.CreateSetupAsync()).ProductRequest("6204"));
        var name = CatalogTestData.NewName("Lityum EP2");
        var other = CatalogTestData.NewName("Başka");

        var refused = await admin.ImportAsync("esdeger-gruplari", ExcelTestData.Xlsx(GroupHeaders,
            [name, lgmt.InternalCode, "Lityum sabunlu"],
            [name, lgmt.InternalCode.ToLowerInvariant(), ""],
            [other, lgmt.InternalCode, ""],
            [name, bearing.InternalCode, ""],
            [name, "YOK-000001", ""]));
        Assert.Equal(4, refused.Invalid);
        Assert.Contains(refused.Issues, i => i.Row == 3 && i.Message.StartsWith("2. satırla aynı", StringComparison.Ordinal));
        Assert.Contains(refused.Issues, i => i.Row == 4 && i.Message.Contains("başka bir gruba", StringComparison.Ordinal));
        Assert.Contains(refused.Issues, i => i.Row == 5 && i.Message.Contains("Elle kategorilerin", StringComparison.Ordinal));
        Assert.Contains(refused.Issues, i => i.Row == 6 && i.Message.StartsWith("Kart bulunamadı", StringComparison.Ordinal));

        var first = await admin.ImportAsync("esdeger-gruplari", ExcelTestData.Xlsx(GroupHeaders, [name, lgmt.InternalCode, "Lityum sabunlu"], [name, alvania.InternalCode, "yok sayılır"]));
        Assert.Equal(2, first.Created);

        // A second file adds a member and leaves the first two where they are.
        var second = await admin.ImportAsync("esdeger-gruplari", ExcelTestData.Xlsx(GroupHeaders, [name.ToUpperInvariant(), mobil.InternalCode, ""], [name, lgmt.InternalCode, ""]));
        Assert.Equal((1, 1), (second.Created, second.Unchanged));

        var group = Assert.Single((await admin.GetFromJsonAsync<List<EquivalenceGroupSummary>>($"/api/equivalence/groups?q={Uri.EscapeDataString(name)}", Ct))!);
        Assert.Equal((3, "Lityum sabunlu"), (group.MemberCount, group.Note));

        var elsewhere = await admin.ImportAsync("esdeger-gruplari", ExcelTestData.Xlsx(GroupHeaders, [other, alvania.InternalCode, ""]));
        Assert.Contains(elsewhere.Issues, i => i.Message == $"{alvania.InternalCode} kartı \"{name}\" grubunda; önce oradan çıkarın.");
    }
}

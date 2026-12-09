using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Excel;
using Otomasyon.Modules.Catalog.Equivalence;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The dictionary, class relation and base code alias templates (issue 13, step 9): the default dictionary file goes in
/// clean, the version goes up once per file (never in a dry run), keys and chains are checked across the file.
/// </summary>
public sealed class ExcelEquivalenceImportTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static readonly string[] AffixHeaders = ["Kategori", "Konum", "Jeton", "Marka", "Sınıflar", "Etki", "Açıklama", "Aktif", "Kaynak", "Not"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_default_dictionary_file_passes_the_dry_run_and_its_write_raises_the_version_once()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        foreach (var brand in EquivalenceDefaultFiles.Affixes().SelectMany(a => a.Brands).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            await admin.CreateBrandAsync(brand);
        }

        var categories = EquivalenceDefaultFiles.Categories();
        var ids = new Dictionary<string, Guid>();
        foreach (var category in categories)
        {
            var parent = category.Key.Contains('/', StringComparison.Ordinal) ? ids[category.Group] : (Guid?)null;
            ids[category.Key] = (await admin.PostAsync<CategorySummary>("/api/categories", new SaveCategoryRequest(
                category.Name, category.Prefix, parent, CodeScheme: category.Scheme))).Id;
        }

        // The defaults file has one row per token and a comma list of brands: the template takes one brand per row.
        var rows = EquivalenceDefaultFiles.Affixes()
            .SelectMany(a => (a.Brands.Count == 0 ? [""] : a.Brands).Select(brand => new[]
            {
                categories.Single(c => c.Key == a.Group).Name, EquivalenceImport.PositionText(a.Position), a.Token, brand,
                string.Join(";", a.Classes), EquivalenceImport.EffectText(a.Effect), a.Description ?? string.Empty, "", a.Source.ToString(), a.Note ?? string.Empty,
            }))
            .ToArray();
        var file = ExcelTestData.Xlsx(AffixHeaders, rows);
        var before = await DatabaseSnapshot.TakeAsync(factory);
        var version = await factory.VersionAsync();

        var dry = await admin.TryAsync("ek-kod-sozlugu", file);

        Assert.True(dry.Invalid == 0, dry.Describe());
        Assert.Equal(rows.Length, dry.Created);
        Assert.Empty(DatabaseSnapshot.Changed(before, await DatabaseSnapshot.TakeAsync(factory)));

        var written = await admin.ImportAsync("ek-kod-sozlugu", file);
        Assert.True(written.Committed, written.Describe());
        Assert.Equal(version + 1, await factory.VersionAsync());
        Assert.Contains(EquivalenceImport.RecomputeNote, written.Notes);

        var again = await admin.ImportAsync("ek-kod-sozlugu", file, "&mode=update");
        Assert.Equal(rows.Length, again.Unchanged);
        Assert.Equal(version + 1, await factory.VersionAsync());
    }

    [Fact]
    public async Task Dictionary_rows_are_checked_and_an_update_writes_the_filled_cells()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await admin.CreateCategoryAsync();
        var file = ExcelTestData.Xlsx(AffixHeaders,
            [category.Name, "Sonek", "ZZ", "", "KAPAK-2", "Belirleyici", "İki kapaklı", "", "", ""],
            [category.Name, "sonek", "zz", "", "", "Nötr", "", "", "", ""],
            [category.Name, "Arada", "C3", "", "", "Nötr", "", "", "", ""],
            ["Yok Böyle", "Sonek", "C4", "", "", "Nötr", "", "", "", ""],
            [category.Name, "Sonek", "C5", "Yok Böyle Marka", "", "Nötr", "", "", "", ""],
            [category.Name, "Sonek", "C6", "", "", "", "", "", "", ""]);

        var refused = await admin.ImportAsync("ek-kod-sozlugu", file);

        Assert.Equal(5, refused.Invalid);
        Assert.Contains(refused.Issues, i => i.Row == 3 && i.Message.StartsWith("2. satırla aynı", StringComparison.Ordinal));
        Assert.Contains(refused.Issues, i => i.Row == 4 && i.Column == "Konum");
        Assert.Contains(refused.Issues, i => i.Row == 5 && i.Column == "Kategori");
        Assert.Contains(refused.Issues, i => i.Row == 6 && i.Column == "Marka");
        Assert.Contains(refused.Issues, i => i.Row == 7 && i.Column == "Etki");

        await admin.ImportAsync("ek-kod-sozlugu", ExcelTestData.Xlsx(AffixHeaders, [category.Name, "Sonek", "ZZ", "", "KAPAK-2", "Belirleyici", "İki kapaklı", "", "", ""]));
        var version = await factory.VersionAsync();
        var update = await admin.ImportAsync("ek-kod-sozlugu", ExcelTestData.Xlsx(AffixHeaders, [category.Name, "Sonek", "ZZ", "", "", "", "Kapaklı", "Hayır", "", ""]), "&mode=update");

        Assert.Equal(1, update.Updated);
        Assert.Equal(version + 1, await factory.VersionAsync());
        var entry = (await admin.GetFromJsonAsync<List<AffixDefinitionSummary>>($"/api/affixes?categoryId={category.Id}", Ct))!.Single(a => a.Token == "ZZ");
        Assert.Equal(["KAPAK-2"], entry.Classes);
        Assert.Equal((AffixEffect.Determining, "Kapaklı", false, AffixSource.Excel), (entry.Effect, entry.Description!, entry.IsActive, entry.Source));
    }

    [Fact]
    public async Task Class_relations_need_dictionary_classes_and_raise_no_version()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await admin.CreateCategoryAsync();
        await admin.ImportAsync("ek-kod-sozlugu", ExcelTestData.Xlsx(AffixHeaders,
            [category.Name, "Sonek", "RS", "", "SINIF-A", "Belirleyici", "", "", "", ""],
            [category.Name, "Sonek", "RZ", "", "SINIF-B", "Belirleyici", "", "", "", ""]));
        var version = await factory.VersionAsync();
        string[] headers = ["Sınıf A", "Sınıf B", "Not"];

        var report = await admin.ImportAsync("sinif-iliskileri", ExcelTestData.Xlsx(headers,
            ["sinif-b", "SINIF-A", "Koşullu"], ["SINIF-A", "SINIF-B", ""], ["SINIF-A", "YOK-SINIF", ""]));
        Assert.Equal(2, report.Invalid);
        Assert.Contains(report.Issues, i => i.Row == 3 && i.Message.StartsWith("2. satırla aynı", StringComparison.Ordinal));
        Assert.Contains(report.Issues, i => i.Row == 4 && i.Column == "Sınıf B" && i.Message.StartsWith("YOK-SINIF sınıfı sözlükte", StringComparison.Ordinal));

        var written = await admin.ImportAsync("sinif-iliskileri", ExcelTestData.Xlsx(headers, ["sinif-b", "SINIF-A", "Koşullu"]));
        Assert.Equal(1, written.Created);
        Assert.Equal(version, await factory.VersionAsync());
        var relations = (await admin.GetFromJsonAsync<List<ClassRelationSummary>>("/api/equivalence/class-relations", Ct))!;
        Assert.Contains(relations, r => (r.ClassA, r.ClassB, r.Note) == ("SINIF-A", "SINIF-B", "Koşullu"));
    }

    [Fact]
    public async Task Base_code_aliases_refuse_chains_and_a_tam_file_raises_the_version_once()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await admin.CreateCategoryAsync();
        string[] headers = ["Kategori", "Kimden", "Kime", "Tür", "Not"];
        var version = await factory.VersionAsync();

        var chained = await admin.ImportAsync("ana-kod-esleri", ExcelTestData.Xlsx(headers,
            [category.Name, "3206", "5206", "Tam", ""], [category.Name, "2206", "3206", "Tam", ""], [category.Name, "1206", "1307", "Belki", ""]));
        Assert.Equal(2, chained.Invalid);
        Assert.Contains(chained.Issues, i => i.Row == 3 && i.Column == "Kime" && i.Message.StartsWith("Eşler zincirlenemez", StringComparison.Ordinal));
        Assert.Contains(chained.Issues, i => i.Row == 4 && i.Column == "Tür");
        Assert.Equal(version, await factory.VersionAsync());

        var full = await admin.ImportAsync("ana-kod-esleri", ExcelTestData.Xlsx(headers,
            [category.Name, "3206", "5206", "Tam", ""], [category.Name, "68 04", "61804", "Tam", ""]));
        Assert.Equal(2, full.Created);
        Assert.Equal(version + 1, await factory.VersionAsync());

        var conditional = await admin.ImportAsync("ana-kod-esleri", ExcelTestData.Xlsx(headers, [category.Name, "UC205", "YAR205", "Koşullu", ""]));
        Assert.Equal(1, conditional.Created);
        Assert.Equal(version + 1, await factory.VersionAsync());
        var aliases = (await admin.GetFromJsonAsync<List<BaseCodeAliasSummary>>($"/api/equivalence/base-aliases?categoryId={category.Id}", Ct))!;
        Assert.Contains(aliases, a => (a.FromCode, a.ToCode, a.Kind) == ("6804", "61804", BaseCodeAliasKind.Full));
    }
}

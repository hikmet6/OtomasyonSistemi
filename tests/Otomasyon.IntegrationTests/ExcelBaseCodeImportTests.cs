using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>The "Ana kodlar ve ölçüler" Excel template (issue 13, step 8): one category, its attribute columns, values-only updates, belt codes.</summary>
public sealed class ExcelBaseCodeImportTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const string Key = "ana-kodlar";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_template_carries_the_category_attributes_and_needs_a_category()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await CategoryAsync(admin);

        var bytes = await admin.GetByteArrayAsync($"/api/excel/templates/{Key}/file?categoryId={category.Id}", Ct);
        using var missing = await admin.GetAsync($"/api/excel/templates/{Key}/file", Ct);

        Assert.Equal(["Kategori", "Ana kod", "İç çap (mm)", "Dış çap (mm)", "Kafes"], ExcelTestData.ReadSheet(bytes)[0]);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
    }

    [Fact]
    public async Task New_codes_are_added_with_their_values_and_bad_rows_stop_the_file()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await CategoryAsync(admin);
        string[] headers = ["Kategori", "Ana kod", "İç çap (mm)", "Dış çap (mm)", "Kafes"];
        var bad = ExcelTestData.Xlsx(headers,
            [category.Name, "6204", "20", "47", "Çelik"],
            ["", "6204", "", "", ""],
            ["Başka", "6205", "", "", ""],
            ["", "6206", "otuz", "", ""]);

        var refused = await admin.ImportAsync(Key, bad, $"&categoryId={category.Id}");
        Assert.False(refused.Committed);
        Assert.Equal(3, refused.Invalid);
        Assert.Contains(refused.Issues, i => i.Row == 3 && i.Message == "2. satırla aynı kayıt; her kayıt dosyada bir kez olmalı.");
        Assert.Contains(refused.Issues, i => i.Row == 4 && i.Column == "Kategori");
        Assert.Contains(refused.Issues, i => i.Row == 5 && i.Column == "İç çap (mm)");

        var written = await admin.ImportAsync(Key, ExcelTestData.Xlsx(headers, [category.Name, "6204", "20", "47", "Çelik"], ["", "6205", "25", "", ""]), $"&categoryId={category.Id}");

        Assert.True(written.Committed, written.Describe());
        Assert.Equal(2, written.Created);
        var codes = await ListAsync(admin, category.Id);
        var first = codes.Single(c => c.CanonicalCode == "6204");
        Assert.Equal(3, first.Values.Count);
        Assert.Contains(first.Values, v => v.NumberValue == 47m);
        Assert.Single(codes.Single(c => c.CanonicalCode == "6205").Values);
    }

    [Fact]
    public async Task An_update_writes_the_filled_values_only_and_never_renames_the_code()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await CategoryAsync(admin);
        var inner = category.Attributes.Single(a => a.Name == "İç çap").Id;
        var outer = category.Attributes.Single(a => a.Name == "Dış çap").Id;
        await admin.PostAsync<BaseCodeSummary>("/api/base-codes", new SaveBaseCodeRequest("6304", category.Id, [new(inner, 20, null), new(outer, 52, null)]));
        string[] headers = ["Ana kod", "Dış çap (mm)"];
        var file = ExcelTestData.Xlsx(headers, ["6-304", "53"]);

        var addOnly = await admin.ImportAsync(Key, file, $"&categoryId={category.Id}");
        var update = await admin.ImportAsync(Key, file, $"&categoryId={category.Id}&mode=update");
        var again = await admin.ImportAsync(Key, file, $"&categoryId={category.Id}&mode=update");

        Assert.Equal(1, addOnly.Unchanged);
        Assert.Equal(1, update.Updated);
        Assert.Equal(1, again.Unchanged);
        var code = (await ListAsync(admin, category.Id)).Single(c => c.CanonicalCode == "6304");
        Assert.Equal("6304", code.Code);
        Assert.Contains(code.Values, v => v.AttributeId == inner && v.NumberValue == 20m);
        Assert.Contains(code.Values, v => v.AttributeId == outer && v.NumberValue == 53m);
    }

    [Fact]
    public async Task A_value_the_writer_refuses_is_reported_under_its_own_column()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await CategoryAsync(admin);
        await admin.PostAsync<BaseCodeSummary>("/api/base-codes", new SaveBaseCodeRequest("6404", category.Id, []));
        string[] headers = ["Ana kod", "İç çap (mm)", "Dış çap (mm)", "Kafes"];
        var file = ExcelTestData.Xlsx(headers,
            ["6404", "", "100000000000000", ""],
            ["6405", "", "", new string('x', 101)],
            [new string('6', 61), "", "", ""]);

        var report = await admin.TryAsync(Key, file, $"&categoryId={category.Id}&mode=update");

        Assert.Equal(
            [
                (2, "Dış çap (mm)", "\"Dış çap\" için bir sayı girin."),
                (3, "Kafes", "\"Kafes\" için en fazla 100 karakterlik bir metin girin."),
            ],
            report.Issues.Where(i => i.Row < 4).Select(i => (i.Row, i.Column, i.Message)));
        Assert.Equal("Ana kod", Assert.Single(report.Issues, i => i.Row == 4).Column);
    }

    [Fact]
    public async Task In_a_belt_category_the_code_is_read_as_a_belt()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        using (var load = await admin.PostAsync("/api/belt-profiles/load-defaults", null, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, load.StatusCode);
        }

        var belts = await admin.CreateCategoryAsync(scheme: CodeScheme.Belt);
        var file = ExcelTestData.Xlsx(["Ana kod"], ["SPB 2000 Lw"], ["spb-2000 lw"], ["17 x 1000"]);

        var report = await admin.TryAsync(Key, file, $"&categoryId={belts.Id}");

        Assert.Equal(1, report.Created);
        Assert.Contains(report.Issues, i => i.Row == 3 && i.Message.StartsWith("2. satırla aynı", StringComparison.Ordinal));
        Assert.Contains(report.Issues, i => i.Row == 4 && i.Column == "Ana kod");
    }

    private static Task<CategorySummary> CategoryAsync(HttpClient admin) =>
        admin.CreateCategoryAsync(attributes:
        [
            new SaveAttributeRequest(null, "İç çap", "mm", AttributeValueType.Number, true, true),
            new SaveAttributeRequest(null, "Dış çap", "mm", AttributeValueType.Number, false, true),
            new SaveAttributeRequest(null, "Kafes", null, AttributeValueType.Text, false, false),
        ]);

    private static async Task<List<BaseCodeSummary>> ListAsync(HttpClient admin, Guid categoryId) =>
        (await admin.GetFromJsonAsync<List<BaseCodeSummary>>($"/api/base-codes?categoryId={categoryId}", Ct))!;
}

using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>The "Min/maks" Excel template (issue 13, step 8): a card update that touches the location levels only.</summary>
public sealed class ExcelMinMaxImportTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const string Key = "min-maks";

    private static readonly string[] Headers = ["İç kod", "Marka", "Tam kod", "Lokasyon kodu", "Min", "Maks"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Levels_are_added_and_changed_and_nothing_else_of_the_card_moves()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var first = await admin.CreateBranchAsync();
        var second = await admin.CreateBranchAsync();
        var card = await admin.CreateProductAsync(setup.ProductRequest("32204", "Konik") with
        {
            Note = "Kalsın", LocationLevels = [new LocationLevel(first.Id, 2, 10)],
        });
        var file = ExcelTestData.Xlsx(Headers,
            [card.InternalCode, "", "", first.Code, "", "12"],
            ["", setup.Brand.Name, "32204", second.Code.ToLowerInvariant(), "1", "4"]);

        var report = await admin.ImportAsync(Key, file);

        Assert.True(report.Committed, report.Describe());
        Assert.Equal((1, 1), (report.Created, report.Updated));
        var after = (await admin.GetFromJsonAsync<ProductSummary>($"/api/products/{card.Id}", Ct))!;
        Assert.Equal(("Konik", "Kalsın", card.InternalCode), (after.Name, after.Note!, after.InternalCode));
        Assert.Contains(new LocationLevel(first.Id, 2, 12), after.LocationLevels);
        Assert.Contains(new LocationLevel(second.Id, 1, 4), after.LocationLevels);

        var again = await admin.ImportAsync(Key, file);
        Assert.Equal(2, again.Unchanged);
    }

    [Fact]
    public async Task A_min_maks_row_writes_the_levels_only_and_does_not_check_the_rest_of_the_card_again()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var branch = await admin.CreateBranchAsync();
        var card = await admin.CreateProductAsync(setup.ProductRequest("6306"));
        var other = await admin.CreateProductAsync(setup.ProductRequest("6307"));

        // The card's stored base code no longer matches its full code (as after a dictionary change): a full card save
        // would refuse it ("Tam kod ... ana kodunu gösteriyor"), a min/maks row must not care.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Otomasyon.Modules.Catalog.Persistence.CatalogDbContext>();
            await db.Products.Where(p => p.Id == card.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.BaseCodeId, other.BaseCodeId), Ct);
        }

        var report = await admin.ImportAsync(Key, ExcelTestData.Xlsx(Headers, [card.InternalCode, "", "", branch.Code, "3", "9"]));

        Assert.True(report.Committed, report.Describe());
        var after = (await admin.GetFromJsonAsync<ProductSummary>($"/api/products/{card.Id}", Ct))!;
        Assert.Equal(new LocationLevel(branch.Id, 3, 9), Assert.Single(after.LocationLevels));
        Assert.Equal(other.BaseCodeId, after.BaseCodeId);
    }

    [Fact]
    public async Task A_belt_is_found_by_another_spelling_of_its_code_and_by_its_own_spelling_first()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        using (var load = await admin.PostAsync("/api/belt-profiles/load-defaults", null, Ct))
        {
            Assert.True(load.IsSuccessStatusCode);
        }

        var setup = await admin.CreateSetupAsync();
        var branch = await admin.CreateBranchAsync();
        var belts = await admin.CreateCategoryAsync(scheme: CodeScheme.Belt);
        var written = await admin.CreateProductAsync(setup.ProductRequest("SPC 5300 Lw") with { CategoryId = belts.Id });
        await admin.CreateProductAsync(setup.ProductRequest("SPB2000") with { CategoryId = belts.Id });
        var exact = await admin.CreateProductAsync(setup.ProductRequest("SPB 2000 Lw") with { CategoryId = belts.Id });

        // A code read as a belt means no card outside the belt categories.
        await admin.CreateProductAsync(setup.ProductRequest("SPA 1500 Lw"));
        var report = await admin.ImportAsync(Key, ExcelTestData.Xlsx(Headers,
            ["", setup.Brand.Name, "SPC5300", branch.Code, "1", "4"],
            ["", setup.Brand.Name, "spb-2000 lw", branch.Code, "2", "5"]));
        var elsewhere = await admin.TryAsync(Key, ExcelTestData.Xlsx(Headers,
            ["", setup.Brand.Name, "SPA1500", branch.Code, "1", "2"],
            ["", (await admin.CreateBrandAsync()).Name, "SPC5300", branch.Code, "1", "2"]));

        Assert.True(report.Committed, report.Describe());
        Assert.Equal([new LocationLevel(branch.Id, 1, 4)], (await admin.CardAsync(written.Id)).LocationLevels);
        Assert.Equal([new LocationLevel(branch.Id, 2, 5)], (await admin.CardAsync(exact.Id)).LocationLevels);
        Assert.Equal([(2, "Tam kod"), (3, "Tam kod")], elsewhere.Issues.Select(i => (i.Row, i.Column!)));
    }

    [Fact]
    public async Task Bad_rows_are_reported_and_nothing_is_written()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var branch = await admin.CreateBranchAsync();
        var card = await admin.CreateProductAsync(setup.ProductRequest("32205") with { LocationLevels = [new LocationLevel(branch.Id, 2, 10)] });
        var file = ExcelTestData.Xlsx(Headers,
            [card.InternalCode, "", "", branch.Code, "11", ""],
            ["", setup.Brand.Name, "99999", branch.Code, "1", "2"],
            [card.InternalCode, "", "", "YOKBOYLE", "1", "2"],
            [card.InternalCode, "", "", branch.Code, "1", "2"]);

        var report = await admin.ImportAsync(Key, file);

        Assert.False(report.Committed);
        Assert.Contains(report.Issues, i => i.Row == 2 && i.Column == "Min" && i.Message.Contains("büyük olamaz", StringComparison.Ordinal));
        Assert.Contains(report.Issues, i => i.Row == 3 && i.Column == "Tam kod");
        Assert.Contains(report.Issues, i => i.Row == 4 && i.Column == "Lokasyon kodu");
        Assert.Contains(report.Issues, i => i.Row == 5 && i.Message.StartsWith("2. satırla aynı", StringComparison.Ordinal));
        var after = (await admin.GetFromJsonAsync<ProductSummary>($"/api/products/{card.Id}", Ct))!;
        Assert.Equal([new LocationLevel(branch.Id, 2, 10)], after.LocationLevels);
    }

    [Fact]
    public async Task A_row_whose_card_is_not_found_says_so_in_these_words()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var branch = await admin.CreateBranchAsync();
        var file = ExcelTestData.Xlsx(Headers,
            ["YOK-000001", "", "", branch.Code, "1", "2"],
            ["", setup.Brand.Name, "99999", branch.Code, "1", "2"],
            ["", setup.Brand.Name, "", branch.Code, "1", "2"],
            ["", "Yok Böyle Marka", "99999", branch.Code, "1", "2"]);

        var report = await admin.TryAsync(Key, file);

        Assert.Equal(
            [
                (2, "İç kod", "Kart bulunamadı: 'YOK-000001'."),
                (3, "Tam kod", $"Kart bulunamadı: {setup.Brand.Name} 99999 (min/maks yalnız var olan karta yazılır)."),
                (4, "İç kod", "Kart için İç kod ya da Marka ve Tam kod yazın."),
                (5, "Marka", "Marka bulunamadı: 'Yok Böyle Marka' (Tanımlar › Markalar'a ekleyin ya da yazımı düzeltin)."),
            ],
            report.Issues.Select(i => (i.Row, i.Column, i.Message)));
    }
}

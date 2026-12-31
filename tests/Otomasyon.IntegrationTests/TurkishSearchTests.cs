using System.Net.Http.Json;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Parties;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Modules.Reporting.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Names are searched and kept unique by their folded search key (<c>SearchText.Fold</c>), not by the database
/// collation: "istanbul" finds "İSTANBUL RULMAN", and "timken" typed with a dotted i still finds "TIMKEN".
/// </summary>
public sealed class TurkishSearchTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("istanbul")]
    [InlineData("İSTANBUL")]
    [InlineData("Istanbul")]
    [InlineData("ıstanbul rulman")]
    public async Task A_party_title_is_found_whatever_i_the_search_uses(string query)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var party = await PartyAsync(admin, "İSTANBUL RULMAN");

        var found = await admin.GetFromJsonAsync<List<PartyListItem>>($"/api/parties?q={Uri.EscapeDataString(query)}", Ct);

        Assert.Contains(found!, p => p.Id == party.Id);
    }

    [Fact]
    public async Task A_party_title_is_found_without_its_turkish_letters()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var party = await PartyAsync(admin, "ÇAĞ Şanzıman Öğütücü");

        var byCag = await admin.GetFromJsonAsync<List<PartyListItem>>("/api/parties?q=cag", Ct);
        var bySanziman = await admin.GetFromJsonAsync<List<PartyListItem>>("/api/parties?q=sanziman%20ogut", Ct);

        Assert.Contains(byCag!, p => p.Id == party.Id);
        Assert.Contains(bySanziman!, p => p.Id == party.Id);
    }

    [Fact]
    public async Task A_brand_is_found_by_its_name_typed_with_either_i_and_a_second_spelling_is_a_duplicate()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var timken = await admin.CreateBrandAsync("TIMKEN");
        var other = await admin.CreateBrandAsync("Koyo");

        var byPlain = await admin.GetFromJsonAsync<List<BrandSummary>>("/api/brands?q=timken", Ct);
        var byDotted = await admin.GetFromJsonAsync<List<BrandSummary>>($"/api/brands?q={Uri.EscapeDataString("tİmken")}", Ct);
        using var duplicate = await admin.PostAsJsonAsync("/api/brands", new SaveBrandRequest("Timken"), Ct);
        using var dottedDuplicate = await admin.PostAsJsonAsync("/api/brands", new SaveBrandRequest("TİMKEN"), Ct);
        using var renamed = await admin.PutAsJsonAsync($"/api/brands/{other.Id}", new SaveBrandRequest(" tımken "), Ct);

        Assert.Equal(timken.Id, Assert.Single(byPlain!).Id);
        Assert.Equal(timken.Id, Assert.Single(byDotted!).Id);
        await BranchTests.AssertValidationAsync(duplicate, "name");
        await BranchTests.AssertValidationAsync(dottedDuplicate, "name");
        await BranchTests.AssertValidationAsync(renamed, "name");
    }

    [Fact]
    public async Task A_unit_name_is_unique_and_searched_by_its_search_key()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var pair = await admin.CreateUnitAsync("Çift");

        var found = await admin.GetFromJsonAsync<List<UnitSummary>>("/api/units?q=cift", Ct);
        using var duplicate = await admin.PostAsJsonAsync("/api/units", new SaveUnitRequest("CİFT", "çf"), Ct);

        Assert.Equal(pair.Id, Assert.Single(found!).Id);
        await BranchTests.AssertValidationAsync(duplicate, "name");
    }

    [Fact]
    public async Task A_category_is_searched_by_its_search_key()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await admin.PostAsync<CategorySummary>(
            "/api/categories", new SaveCategoryRequest("Işıklı Göstergeler", CatalogTestData.NewPrefix()));

        var found = await admin.GetFromJsonAsync<List<CategorySummary>>("/api/categories?q=isikli%20goster", Ct);

        Assert.Equal(category.Id, Assert.Single(found!).Id);
    }

    [Fact]
    public async Task A_product_name_is_found_without_its_turkish_letters_and_with_either_i()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var product = await admin.CreateProductAsync(setup.ProductRequest("6204-ZZ", "ÇAĞ İstanbul Dişli Takımı"));

        foreach (var query in new[] { "cag", "çağ", "istanbul", "İSTANBUL", "disli tak" })
        {
            var found = await admin.GetFromJsonAsync<List<ProductSummary>>($"/api/products?q={Uri.EscapeDataString(query)}", Ct);
            Assert.Contains(found!, p => p.Id == product.Id);
        }
    }

    /// <summary>"Raf harfi" of Raf İçeriği: the letter as a Turkish keyboard writes it.</summary>
    [Theory]
    [InlineData("i")]
    [InlineData("ı")]
    [InlineData("İ")]
    public async Task A_shelf_letter_is_found_whatever_i_is_typed(string letter)
    {
        var world = await StockWorld.CreateAsync(factory, true, "I01", "A01");
        var grease = await world.GreaseAsync();
        await world.ReceiveAsync(grease.Id, "I01", 5);
        await world.ReceiveAsync(grease.Id, "A01", 5);

        var found = await world.Admin.BinContentsReportAsync($"?branchId={world.Branch.Id}&prefix={Uri.EscapeDataString(letter)}");

        Assert.Equal("I01", Assert.Single(found.Items).BinCode);
    }

    /// <summary>The shelves of a location, their Excel file, a typed label and the counts of a shelf: a shelf code may hold an I too.</summary>
    [Theory]
    [InlineData("i")]
    [InlineData("ı")]
    [InlineData("İ")]
    public async Task A_shelf_is_found_by_its_letter_code_and_label_whatever_i_is_typed(string letter)
    {
        var world = await StockWorld.CreateAsync(factory, true, "I01", "A01");
        await world.Admin.StartedAsync(world.Bin("I01").Id);
        await world.Admin.StartedAsync(world.Bin("A01").Id);
        var typed = Uri.EscapeDataString(letter);
        var bins = $"/api/branches/{world.Branch.Id}/bins?kind=Shelf";

        var byLetter = await world.Admin.GetFromJsonAsync<List<BinInfo>>($"{bins}&prefix={typed}", Ct);
        var byCode = await world.Admin.GetFromJsonAsync<List<BinInfo>>($"{bins}&q={typed}01", Ct);
        var (fileByLetter, _) = await ReportExportTests.FileAsync(world.Admin, "raflar", $"branchId={world.Branch.Id}&prefix={typed}");
        var (fileByCode, _) = await ReportExportTests.FileAsync(world.Admin, "raflar", $"branchId={world.Branch.Id}&q={typed}01");
        var byLabel = await world.Admin.GetFromJsonAsync<BinInfo>($"/api/bins/resolve?label=B:{world.Branch.Code}:{typed}01", Ct);
        var counts = await world.Admin.GetFromJsonAsync<CountList>($"/api/counts?branchId={world.Branch.Id}&q={typed}01", Ct);

        Assert.Equal("I01", Assert.Single(byLetter!).Code);
        Assert.Equal("I01", Assert.Single(byCode!).Code);
        Assert.Contains("I01", Assert.Single(fileByLetter.Skip(1)));
        Assert.Contains("I01", Assert.Single(fileByCode.Skip(1)));
        Assert.Equal("I01", byLabel!.Code);
        Assert.Equal("I01", Assert.Single(counts!.Items).BinCode);
    }

    /// <summary>Other modules ask the directory with the codes as they were typed.</summary>
    [Fact]
    public async Task The_shelf_directory_reads_a_turkish_i_as_the_plain_one()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await InventoryTestData.CreateBranchAsync(admin, "IST-1");
        var shelf = await InventoryTestData.CreateBinAsync(admin, branch.Id, "PI01");

        await using var scope = factory.Services.CreateAsyncScope();
        var found = await scope.ServiceProvider.GetRequiredService<IBinDirectory>().FindByCodeAsync("ıst-1", "pı01", Ct);

        Assert.Equal(shelf.Id, found?.Id);
    }

    /// <summary>The product picker folds these letters; the product list, its Excel file and the reports must find the same card.</summary>
    [Theory]
    [InlineData("ı")]
    [InlineData("İ")]
    public async Task An_internal_code_typed_with_a_turkish_i_is_found_in_the_product_list_and_the_reports(string letter)
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var prefix = $"I{CatalogTestData.NewPrefix()[1..]}";
        var category = await world.Admin.CreateCategoryAsync(prefix);
        var card = await world.Admin.CreateProductAsync(new SaveProductRequest(category.Id, null, world.Brand.Id, "6204", null, world.Piece.Id));
        await world.ReceiveAsync(card.Id, "AA01", 5);
        await world.SellAsync(card.Id, "AA01", 2);
        var typed = Uri.EscapeDataString(letter + card.InternalCode[1..].ToLowerInvariant());

        Assert.StartsWith("I", card.InternalCode, StringComparison.Ordinal);
        (string Where, IEnumerable<Guid> Found)[] places =
        [
            ("products", (await world.Admin.GetFromJsonAsync<List<ProductSummary>>($"/api/products?q={typed}", Ct))!.Select(p => p.Id)),
            ("stock status", (await world.Admin.StockStatusAsync($"?q={typed}")).Items.Select(r => r.ProductId)),
            ("balances", (await world.Admin.StockBalancesAsync($"?q={typed}")).Items.Select(r => r.ProductId)),
            ("sales", (await world.Admin.ReportAsync<SaleGroupList>($"/reports/sales/groups?q={typed}")).Items.SelectMany(g => g.Members).Select(m => m.ProductId)),
            ("purchase", (await world.Admin.ReportAsync<PurchaseSuggestionList>($"/reports/purchase-suggestion?all=true&text={typed}")).Items.SelectMany(r => r.Cards).Select(c => c.ProductId)),
        ];
        Assert.Empty(places.Where(p => !p.Found.SequenceEqual([card.Id])).Select(p => p.Where));
    }

    [Theory]
    [InlineData("ı")]
    [InlineData("İ")]
    public async Task A_base_code_rule_is_found_by_its_pattern_typed_with_a_turkish_i(string letter)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await admin.CreateCategoryAsync();
        var rule = await admin.PostAsync<BaseCodeRuleSummary>("/api/equivalence/base-rules", new SaveBaseCodeRuleRequest(category.Id, "NKI##", "NKX##"));

        var found = await admin.GetFromJsonAsync<List<BaseCodeRuleSummary>>(
            $"/api/equivalence/base-rules?categoryId={category.Id}&q={Uri.EscapeDataString($"nk{letter}#")}", Ct);

        Assert.Equal([rule.Id], found!.Select(r => r.Id));
    }

    [Fact]
    public async Task Rows_written_before_the_search_key_existed_get_it_at_startup()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var party = await PartyAsync(admin, "Geçici Unvan");
        var brand = await admin.CreateBrandAsync("Geçici Marka");
        var connectionString = factory.Services.GetRequiredService<IConfiguration>().GetConnectionString("Otomasyon");
        await using (var connection = new SqlConnection(connectionString))
        {
            await connection.OpenAsync(Ct);
            await using var command = connection.CreateCommand();
            command.CommandText =
                "UPDATE parties.Parties SET Title = N'ŞİŞLİ ÖZGÜR TİCARET', TitleSearchKey = N'' WHERE Id = @party; " +
                "UPDATE catalog.Brands SET Name = N'Ünlü Çelik', NameSearchKey = N'' WHERE Id = @brand;";
            command.Parameters.AddWithValue("@party", party.Id);
            command.Parameters.AddWithValue("@brand", brand.Id);
            await command.ExecuteNonQueryAsync(Ct);
        }

        await factory.Services.InitializePartiesModuleAsync(Ct);
        await factory.Services.InitializeCatalogModuleAsync(Ct);

        var parties = await admin.GetFromJsonAsync<List<PartyListItem>>("/api/parties?q=sisli%20ozgur", Ct);
        var brands = await admin.GetFromJsonAsync<List<BrandSummary>>("/api/brands?q=unlu%20celik", Ct);
        Assert.Contains(parties!, p => p.Id == party.Id);
        Assert.Contains(brands!, b => b.Id == brand.Id);
    }

    [Fact]
    public async Task Two_old_brands_that_fold_to_the_same_name_do_not_stop_the_startup_and_the_older_keeps_the_key()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var first = await admin.CreateBrandAsync("Eski Bir");
        var second = await admin.CreateBrandAsync("Eski İki");
        var connectionString = factory.Services.GetRequiredService<IConfiguration>().GetConnectionString("Otomasyon");
        await using (var connection = new SqlConnection(connectionString))
        {
            await connection.OpenAsync(Ct);
            await using var command = connection.CreateCommand();
            command.CommandText =
                // The second card is made the older one: the oldest card keeps the key, whatever the ids say.
                "UPDATE catalog.Brands SET Name = N'ÇELİKSAN', NameSearchKey = N'' WHERE Id = @first; " +
                "UPDATE catalog.Brands SET Name = N'Celiksan', NameSearchKey = N'', CreatedAt = DATEADD(day, -1, CreatedAt) WHERE Id = @second;";
            command.Parameters.AddWithValue("@first", first.Id);
            command.Parameters.AddWithValue("@second", second.Id);
            await command.ExecuteNonQueryAsync(Ct);
        }

        await factory.Services.InitializeCatalogModuleAsync(Ct);

        var found = await admin.GetFromJsonAsync<List<BrandSummary>>("/api/brands?q=celiksan", Ct);
        var keyLeftEmpty = await BrandKeyAsync(first.Id);
        using var newcomer = await admin.PostAsJsonAsync("/api/brands", new SaveBrandRequest("CELİKSAN"), Ct);
        using var unchanged = await admin.PutAsJsonAsync($"/api/brands/{first.Id}", new SaveBrandRequest("ÇELİKSAN"), Ct);
        using var renamed = await admin.PutAsJsonAsync($"/api/brands/{first.Id}", new SaveBrandRequest("Çeliksan İkinci"), Ct);

        Assert.Equal(second.Id, Assert.Single(found!).Id);
        Assert.Equal(string.Empty, keyLeftEmpty);
        await BranchTests.AssertValidationAsync(newcomer, "name");
        await BranchTests.AssertValidationAsync(unchanged, "name");
        Assert.True(renamed.IsSuccessStatusCode);
        Assert.Equal("CELIKSAN IKINCI", await BrandKeyAsync(first.Id));
    }

    [Theory]
    [InlineData("/api/brands")]
    [InlineData("/api/units")]
    [InlineData("/api/categories")]
    [InlineData("/api/parties")]
    [InlineData("/api/products")]
    public async Task A_name_made_only_of_marks_is_refused(string url)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        const string marks = "́̈​";
        object body = url switch
        {
            "/api/brands" => new SaveBrandRequest(marks),
            "/api/units" => new SaveUnitRequest(marks, "x"),
            "/api/categories" => new SaveCategoryRequest(marks, CatalogTestData.NewPrefix()),
            "/api/parties" => new SavePartyRequest(marks, PartyKind.Company),
            _ => (await admin.CreateSetupAsync()).ProductRequest("6205-2RS", marks),
        };

        using var response = await admin.PostAsJsonAsync(url, body, Ct);

        await BranchTests.AssertValidationAsync(response, url == "/api/parties" ? "title" : "name");
    }

    [Theory]
    [InlineData("/api/brands?q=%E2%80%8B")]
    [InlineData("/api/units?q=%CC%81")]
    [InlineData("/api/categories?q=%CC%81%CC%88")]
    [InlineData("/api/parties?q=%CC%81%CC%81%CC%81")]
    [InlineData("/api/products?q=%CC%81")]
    public async Task A_search_text_made_only_of_marks_finds_nothing(string url)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await admin.CreateSetupAsync();
        await PartyAsync(admin, "İşaretsiz Cari");

        var found = await admin.GetFromJsonAsync<List<System.Text.Json.JsonElement>>(url, Ct);

        Assert.Empty(found!);
    }

    private async Task<string> BrandKeyAsync(Guid id)
    {
        var connectionString = factory.Services.GetRequiredService<IConfiguration>().GetConnectionString("Otomasyon");
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT NameSearchKey FROM catalog.Brands WHERE Id = @id";
        command.Parameters.AddWithValue("@id", id);
        return (string)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static Task<PartySummary> PartyAsync(HttpClient admin, string title) =>
        admin.PostAsync<PartySummary>("/api/parties", new SavePartyRequest(title, PartyKind.Company, IsCustomer: true));
}

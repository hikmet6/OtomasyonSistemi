using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.IntegrationTests;

public sealed class ProductTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_stock_card_gets_an_internal_code_from_its_category_prefix_and_keeps_its_fields()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();

        var product = await admin.CreateProductAsync(setup.ProductRequest("  6004-2RS  ", "  SKF 6004 2RS rulman ") with
        {
            Note = "  Raf önerisi: AB01 ",
            TrackingType = TrackingType.Lot,
        });

        Assert.Equal($"{setup.Category.CodePrefix}-000001", product.InternalCode);
        Assert.Equal(setup.Category.Id, product.CategoryId);
        Assert.Equal(setup.Brand.Id, product.BrandId);
        Assert.Equal(setup.Unit.Id, product.UnitId);
        Assert.Equal("6004-2RS", product.Designation);
        Assert.Equal("60042RS", product.NormalizedDesignation);
        Assert.Equal("SKF 6004 2RS rulman", product.Name);
        Assert.Equal("Raf önerisi: AB01", product.Note);
        Assert.Equal(TrackingType.Lot, product.TrackingType);
        Assert.True(product.IsActive);
        Assert.Empty(product.Barcodes);
    }

    [Fact]
    public async Task A_blank_name_becomes_the_designation_and_the_tracking_type_defaults_to_none()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();

        var product = await admin.CreateProductAsync(setup.ProductRequest("6204 ZZ C3"));

        Assert.Equal("6204 ZZ C3", product.Name);
        Assert.Equal(TrackingType.None, product.TrackingType);
    }

    [Fact]
    public async Task Internal_codes_count_up_inside_a_category_and_each_category_counts_on_its_own()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var first = await admin.CreateSetupAsync();
        var second = await admin.CreateSetupAsync();

        var a1 = await admin.CreateProductAsync(first.ProductRequest("A1"));
        var a2 = await admin.CreateProductAsync(first.ProductRequest("A2"));
        var b1 = await admin.CreateProductAsync(second.ProductRequest("B1"));

        Assert.Equal($"{first.Category.CodePrefix}-000001", a1.InternalCode);
        Assert.Equal($"{first.Category.CodePrefix}-000002", a2.InternalCode);
        Assert.Equal($"{second.Category.CodePrefix}-000001", b1.InternalCode);
    }

    [Fact]
    public async Task Simultaneous_creations_in_one_category_get_different_internal_codes()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();

        var responses = await Task.WhenAll(Enumerable.Range(0, 16).Select(i =>
            admin.PostAsJsonAsync("/api/products", setup.ProductRequest($"RACE-{i}"), Ct)));
        var products = new List<ProductSummary>();
        foreach (var response in responses)
        {
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            products.Add((await response.Content.ReadFromJsonAsync<ProductSummary>(Ct))!);
            response.Dispose();
        }

        var numbers = products.Select(p => int.Parse(p.InternalCode[(setup.Category.CodePrefix.Length + 1)..], System.Globalization.CultureInfo.InvariantCulture)).Order().ToList();
        Assert.Equal(Enumerable.Range(1, 16), numbers);
        Assert.Matches($"^{setup.Category.CodePrefix}-\\d{{6}}$", products[0].InternalCode);
    }

    [Fact]
    public async Task The_internal_code_never_changes_when_the_card_is_edited()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var product = await admin.CreateProductAsync(setup.ProductRequest("EDIT-1"));
        var otherCategory = await admin.CreateCategoryAsync();

        using var update = await admin.PutAsJsonAsync($"/api/products/{product.Id}", setup.ProductRequest("EDIT-2", "Yeni ad") with { CategoryId = otherCategory.Id }, Ct);
        var updated = await update.Content.ReadFromJsonAsync<ProductSummary>(Ct);

        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.Equal(product.InternalCode, updated!.InternalCode);
        Assert.Equal("EDIT2", updated.NormalizedDesignation);
        Assert.Equal("Yeni ad", updated.Name);
        Assert.Equal(otherCategory.Id, updated.CategoryId);
        Assert.NotNull(updated.UpdatedAt);
    }

    [Fact]
    public async Task The_same_barcode_cannot_be_given_to_two_cards()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var barcode = "869" + Guid.NewGuid().ToString("N")[..10];
        var first = await admin.CreateProductAsync(setup.ProductRequest("BC-1") with { Barcodes = [barcode] });
        var second = await admin.CreateProductAsync(setup.ProductRequest("BC-2"));

        using var onCreate = await admin.PostAsJsonAsync("/api/products", setup.ProductRequest("BC-3") with { Barcodes = [barcode.ToLowerInvariant()] }, Ct);
        using var onUpdate = await admin.PutAsJsonAsync($"/api/products/{second.Id}", setup.ProductRequest("BC-2") with { Barcodes = [barcode] }, Ct);

        await BranchTests.AssertValidationAsync(onCreate, "barcodes");
        await BranchTests.AssertValidationAsync(onUpdate, "barcodes");
        Assert.Equal([barcode], first.Barcodes);
    }

    [Fact]
    public async Task A_card_keeps_its_own_barcodes_when_it_is_saved_again_and_can_swap_them()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var one = "111" + Guid.NewGuid().ToString("N")[..8];
        var two = "222" + Guid.NewGuid().ToString("N")[..8];
        var three = "333" + Guid.NewGuid().ToString("N")[..8];
        var product = await admin.CreateProductAsync(setup.ProductRequest("BC-SELF") with { Barcodes = [one, two] });

        using var again = await admin.PutAsJsonAsync($"/api/products/{product.Id}", setup.ProductRequest("BC-SELF") with { Barcodes = [two, one, three] }, Ct);
        var saved = await again.Content.ReadFromJsonAsync<ProductSummary>(Ct);
        using var fewer = await admin.PutAsJsonAsync($"/api/products/{product.Id}", setup.ProductRequest("BC-SELF") with { Barcodes = [three] }, Ct);
        var reduced = await fewer.Content.ReadFromJsonAsync<ProductSummary>(Ct);
        var other = await admin.CreateProductAsync(setup.ProductRequest("BC-OTHER") with { Barcodes = [one] });

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(new[] { one, three, two }.Order(), saved!.Barcodes.Order());
        Assert.Equal([three], reduced!.Barcodes);
        Assert.Equal([one], other.Barcodes);
    }

    [Fact]
    public async Task Two_simultaneous_saves_of_the_same_barcode_give_one_card_and_one_validation_error()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var barcode = "999" + Guid.NewGuid().ToString("N")[..10];

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(i =>
            admin.PostAsJsonAsync("/api/products", setup.ProductRequest($"BC-RACE-{i}") with { Barcodes = [barcode] }, Ct)));
        var statuses = responses.Select(r => r.StatusCode).ToList();
        foreach (var response in responses)
        {
            response.Dispose();
        }

        Assert.Equal(1, statuses.Count(s => s == HttpStatusCode.Created));
        Assert.Equal(7, statuses.Count(s => s == HttpStatusCode.BadRequest));
    }

    [Fact]
    public async Task Barcodes_are_trimmed_must_not_repeat_and_have_a_limited_length()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var code = "444" + Guid.NewGuid().ToString("N")[..8];

        var product = await admin.CreateProductAsync(setup.ProductRequest("BC-TRIM") with { Barcodes = [$" {code} ", "  "] });
        using var repeated = await admin.PostAsJsonAsync("/api/products", setup.ProductRequest("BC-REP") with { Barcodes = ["555", "555"] }, Ct);
        using var tooLong = await admin.PostAsJsonAsync("/api/products", setup.ProductRequest("BC-LONG") with { Barcodes = [new string('1', 51)] }, Ct);

        Assert.Equal([code], product.Barcodes);
        await BranchTests.AssertValidationAsync(repeated, "barcodes");
        await BranchTests.AssertValidationAsync(tooLong, "barcodes");
    }

    [Fact]
    public async Task Alternative_codes_are_kept_with_their_kind_and_a_normalized_form_that_search_uses()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var oem = "OEM-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var product = await admin.CreateProductAsync(setup.ProductRequest("ALT-1") with
        {
            AltCodes = [new(oem, AltCodeKind.Oem), new("B 53", AltCodeKind.Inch)],
        });

        var found = await SearchAsync(admin, oem.Replace("-", " ").ToLowerInvariant());
        using var badKind = await admin.PostAsJsonAsync("/api/products", setup.ProductRequest("ALT-2") with { AltCodes = [new("X", (AltCodeKind)9)] }, Ct);
        using var blank = await admin.PostAsJsonAsync("/api/products", setup.ProductRequest("ALT-3") with { AltCodes = [new(" ", AltCodeKind.Old)] }, Ct);

        Assert.Equal([new AltCode(oem, AltCodeKind.Oem), new AltCode("B 53", AltCodeKind.Inch)], product.AltCodes);
        Assert.Contains(found, p => p.Id == product.Id);
        await BranchTests.AssertValidationAsync(badKind, "altCodes");
        await BranchTests.AssertValidationAsync(blank, "altCodes");
    }

    [Fact]
    public async Task A_passive_card_stays_in_search_results_and_is_closed_to_new_entries()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var product = await admin.CreateProductAsync(setup.ProductRequest("PASIF-" + Guid.NewGuid().ToString("N")[..6]));

        using var passive = await admin.PutAsJsonAsync($"/api/products/{product.Id}", setup.ProductRequest(product.Designation) with { IsActive = false }, Ct);
        var found = await SearchAsync(admin, product.Designation);

        Assert.Equal(HttpStatusCode.OK, passive.StatusCode);
        var listed = Assert.Single(found, p => p.Id == product.Id);
        Assert.False(listed.IsActive);

        await using var scope = factory.Services.CreateAsyncScope();
        var catalog = scope.ServiceProvider.GetRequiredService<IProductCatalog>();
        Assert.False(await catalog.IsActiveAsync(product.Id, Ct));
        Assert.False((await catalog.FindAsync(product.Id, Ct))!.IsActive);
    }

    [Fact]
    public async Task The_catalog_interface_finds_a_card_and_answers_unit_factors()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var box = await admin.CreateUnitAsync();
        var other = await admin.CreateUnitAsync();
        var product = await admin.CreateProductAsync(setup.ProductRequest("IFACE-1") with { Units = [new(box.Id, 12.5m)] });

        await using var scope = factory.Services.CreateAsyncScope();
        var catalog = scope.ServiceProvider.GetRequiredService<IProductCatalog>();
        var info = await catalog.FindAsync(product.Id, Ct);

        Assert.Equal(product.InternalCode, info!.InternalCode);
        Assert.Equal(setup.Unit.Id, info.BaseUnitId);
        Assert.Equal(setup.Brand.Id, info.BrandId);
        Assert.True(info.IsActive);
        Assert.True(await catalog.IsActiveAsync(product.Id, Ct));
        Assert.Equal(1m, await catalog.GetUnitFactorAsync(product.Id, setup.Unit.Id, Ct));
        Assert.Equal(12.5m, await catalog.GetUnitFactorAsync(product.Id, box.Id, Ct));
        Assert.Null(await catalog.GetUnitFactorAsync(product.Id, other.Id, Ct));
        Assert.Null(await catalog.FindAsync(Guid.NewGuid(), Ct));
        Assert.False(await catalog.IsActiveAsync(Guid.NewGuid(), Ct));
        Assert.Null(await catalog.GetUnitFactorAsync(Guid.NewGuid(), setup.Unit.Id, Ct));
    }

    [Fact]
    public async Task Additional_units_need_a_known_unit_a_positive_factor_and_no_repeats()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var box = await admin.CreateUnitAsync();

        using var unknown = await admin.PostAsJsonAsync("/api/products", setup.ProductRequest("U1") with { Units = [new(Guid.NewGuid(), 2)] }, Ct);
        using var zero = await admin.PostAsJsonAsync("/api/products", setup.ProductRequest("U2") with { Units = [new(box.Id, 0)] }, Ct);
        using var twice = await admin.PostAsJsonAsync("/api/products", setup.ProductRequest("U3") with { Units = [new(box.Id, 2), new(box.Id, 3)] }, Ct);
        using var baseUnit = await admin.PostAsJsonAsync("/api/products", setup.ProductRequest("U4") with { Units = [new(setup.Unit.Id, 2)] }, Ct);

        await BranchTests.AssertValidationAsync(unknown, "units");
        await BranchTests.AssertValidationAsync(zero, "units");
        await BranchTests.AssertValidationAsync(twice, "units");
        await BranchTests.AssertValidationAsync(baseUnit, "units");
    }

    [Fact]
    public async Task The_list_price_is_shown_only_to_those_who_may_see_prices()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var product = await admin.CreateProductAsync(setup.ProductRequest("FIYAT-1") with { ListPrice = 125.5m, Currency = "USD" });
        var (_, plain) = await factory.SignedInWithAsync(admin, "fiyat.yok", CatalogPermissions.ProductsView);
        var (_, priced) = await factory.SignedInWithAsync(admin, "fiyat.var", CatalogPermissions.ProductsView, CatalogPermissions.PriceView);
        using var plainClient = plain;
        using var pricedClient = priced;

        var asAdmin = await admin.GetFromJsonAsync<ProductSummary>($"/api/products/{product.Id}", Ct);
        var asPlain = await plain.GetFromJsonAsync<ProductSummary>($"/api/products/{product.Id}", Ct);
        var asPriced = await priced.GetFromJsonAsync<ProductSummary>($"/api/products/{product.Id}", Ct);
        var plainList = await SearchAsync(plain, "FIYAT-1");

        Assert.Equal(125.5m, product.ListPrice);
        Assert.Equal(125.5m, asAdmin!.ListPrice);
        Assert.Equal("USD", asAdmin.Currency);
        Assert.Equal(125.5m, asPriced!.ListPrice);
        Assert.Null(asPlain!.ListPrice);
        Assert.Null(asPlain.Currency);
        Assert.All(plainList, p => Assert.Null(p.ListPrice));
        Assert.Contains(plainList, p => p.Id == product.Id);
    }

    [Fact]
    public async Task Someone_who_may_not_see_prices_cannot_change_them_and_saving_keeps_the_price()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var product = await admin.CreateProductAsync(setup.ProductRequest("FIYAT-2") with { ListPrice = 80m, Currency = "EUR" });
        var (_, editor) = await factory.SignedInWithAsync(admin, "fiyatsiz.duzenleyen", CatalogPermissions.ProductsView, CatalogPermissions.ProductsManage);
        using var editorClient = editor;

        using var update = await editor.PutAsJsonAsync($"/api/products/{product.Id}", setup.ProductRequest("FIYAT-2", "Yeni ad") with { ListPrice = 1m, Currency = "TRY" }, Ct);
        using var create = await editor.PostAsJsonAsync("/api/products", setup.ProductRequest("FIYAT-3") with { ListPrice = 9m, Currency = "TRY" }, Ct);
        var created = await create.Content.ReadFromJsonAsync<ProductSummary>(Ct);
        var kept = await admin.GetFromJsonAsync<ProductSummary>($"/api/products/{product.Id}", Ct);
        var createdSeen = await admin.GetFromJsonAsync<ProductSummary>($"/api/products/{created!.Id}", Ct);

        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.Equal("Yeni ad", kept!.Name);
        Assert.Equal(80m, kept.ListPrice);
        Assert.Equal("EUR", kept.Currency);
        Assert.Null(createdSeen!.ListPrice);
        Assert.Null(createdSeen.Currency);
    }

    [Fact]
    public async Task A_price_needs_a_known_currency_and_a_currency_needs_a_price()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();

        using var noCurrency = await admin.PostAsJsonAsync("/api/products", setup.ProductRequest("P1") with { ListPrice = 5m }, Ct);
        using var noPrice = await admin.PostAsJsonAsync("/api/products", setup.ProductRequest("P2") with { Currency = "TRY" }, Ct);
        using var unknown = await admin.PostAsJsonAsync("/api/products", setup.ProductRequest("P3") with { ListPrice = 5m, Currency = "XYZ" }, Ct);
        using var negative = await admin.PostAsJsonAsync("/api/products", setup.ProductRequest("P4") with { ListPrice = -1m, Currency = "TRY" }, Ct);
        var lower = await admin.CreateProductAsync(setup.ProductRequest("P5") with { ListPrice = 5m, Currency = "try" });

        await BranchTests.AssertValidationAsync(noCurrency, "listPrice");
        await BranchTests.AssertValidationAsync(noPrice, "listPrice");
        await BranchTests.AssertValidationAsync(unknown, "currency");
        await BranchTests.AssertValidationAsync(negative, "listPrice");
        Assert.Equal("TRY", lower.Currency);
    }

    [Fact]
    public async Task The_preferred_supplier_must_be_a_known_party_marked_as_a_supplier()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var supplier = await admin.CreatePartyAsync(isSupplier: true);
        var customer = await admin.CreatePartyAsync(isSupplier: false);

        var product = await admin.CreateProductAsync(setup.ProductRequest("TED-1") with { PreferredSupplierId = supplier.Id });
        using var unknown = await admin.PostAsJsonAsync("/api/products", setup.ProductRequest("TED-2") with { PreferredSupplierId = Guid.NewGuid() }, Ct);
        using var notSupplier = await admin.PostAsJsonAsync("/api/products", setup.ProductRequest("TED-3") with { PreferredSupplierId = customer.Id }, Ct);

        Assert.Equal(supplier.Id, product.PreferredSupplierId);
        await BranchTests.AssertValidationAsync(unknown, "preferredSupplierId");
        await BranchTests.AssertValidationAsync(notSupplier, "preferredSupplierId");
    }


    [Fact]
    public async Task An_inactive_supplier_cannot_be_chosen_as_the_preferred_supplier()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var supplier = await admin.CreatePartyAsync(isSupplier: true);
        using var passive = await admin.PutAsJsonAsync($"/api/parties/{supplier.Id}", new Otomasyon.Modules.Parties.Contracts.SavePartyRequest(
            supplier.Title, supplier.Kind, IsSupplier: true, IsActive: false), Ct);
        Assert.Equal(HttpStatusCode.OK, passive.StatusCode);

        using var response = await admin.PostAsJsonAsync("/api/products", setup.ProductRequest("TED-PASIF") with { PreferredSupplierId = supplier.Id }, Ct);

        await BranchTests.AssertValidationAsync(response, "preferredSupplierId");
    }

    [Fact]
    public async Task A_clash_on_the_internal_code_is_not_reported_as_a_barcode_problem()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var connectionString = factory.Services.GetRequiredService<IConfiguration>().GetConnectionString("Otomasyon");
        await using (var connection = new Microsoft.Data.SqlClient.SqlConnection(connectionString))
        {
            await connection.OpenAsync(Ct);
            await using var insert = connection.CreateCommand();
            // A card already holds the code the counter will hand out next.
            insert.CommandText =
                "INSERT INTO catalog.Products (Id, CompanyId, InternalCode, CategoryId, BrandId, Designation, NormalizedDesignation, Name, UnitId, TrackingType, IsActive, CreatedAt) " +
                $"SELECT NEWID(), CompanyId, '{setup.Category.CodePrefix}-000001', Id, '{setup.Brand.Id}', 'X', 'X', 'X', '{setup.Unit.Id}', 0, 1, SYSDATETIMEOFFSET() " +
                $"FROM catalog.Categories WHERE Id = '{setup.Category.Id}'";
            await insert.ExecuteNonQueryAsync(Ct);
        }

        using var response = await admin.PostAsJsonAsync("/api/products", setup.ProductRequest("CLASH-1") with { Barcodes = ["777" + Guid.NewGuid().ToString("N")[..8]] }, Ct);

        await BranchTests.AssertValidationAsync(response, "internalCode");
    }

    [Fact]
    public async Task A_stale_update_is_refused_with_a_conflict_and_the_other_users_changes_survive()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var product = await admin.CreateProductAsync(setup.ProductRequest("RV-1") with { Barcodes = ["rv" + Guid.NewGuid().ToString("N")[..8]] });
        Assert.NotEmpty(product.RowVersion);

        using var first = await admin.PutAsJsonAsync($"/api/products/{product.Id}", setup.ProductRequest("RV-1", "Birinci") with { RowVersion = product.RowVersion }, Ct);
        var firstSaved = await first.Content.ReadFromJsonAsync<ProductSummary>(Ct);
        using var stale = await admin.PutAsJsonAsync($"/api/products/{product.Id}", setup.ProductRequest("RV-1", "İkinci") with { RowVersion = product.RowVersion }, Ct);
        var staleText = await stale.Content.ReadAsStringAsync(Ct);
        using var fresh = await admin.PutAsJsonAsync($"/api/products/{product.Id}", setup.ProductRequest("RV-1", "Üçüncü") with { RowVersion = firstSaved!.RowVersion }, Ct);
        var kept = await admin.GetFromJsonAsync<ProductSummary>($"/api/products/{product.Id}", Ct);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.NotEqual(product.RowVersion, firstSaved!.RowVersion);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Contains("başka biri tarafından değiştirildi", staleText, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, fresh.StatusCode);
        Assert.Equal("Üçüncü", kept!.Name);
    }

    [Fact]
    public async Task A_stale_update_that_only_changes_the_children_is_refused_too()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var product = await admin.CreateProductAsync(setup.ProductRequest("RV-2"));
        var barcode = "rw" + Guid.NewGuid().ToString("N")[..8];
        using var other = await admin.PutAsJsonAsync($"/api/products/{product.Id}", setup.ProductRequest("RV-2") with { Barcodes = [barcode], RowVersion = product.RowVersion }, Ct);

        using var stale = await admin.PutAsJsonAsync($"/api/products/{product.Id}", setup.ProductRequest("RV-2") with { RowVersion = product.RowVersion }, Ct);
        var kept = await admin.GetFromJsonAsync<ProductSummary>($"/api/products/{product.Id}", Ct);

        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal([barcode], kept!.Barcodes);
    }
    [Fact]
    public async Task Minimum_and_maximum_are_kept_per_location_and_checked_against_the_locations()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var store = await admin.CreateBranchAsync();
        var warehouse = await admin.CreateBranchAsync();

        var product = await admin.CreateProductAsync(setup.ProductRequest("MIN-1") with
        {
            LocationLevels = [new(store.Id, 5, 20), new(warehouse.Id, null, 100.5m)],
        });
        using var unknown = await admin.PostAsJsonAsync("/api/products", setup.ProductRequest("MIN-2") with { LocationLevels = [new(Guid.NewGuid(), 1, 2)] }, Ct);
        using var inverted = await admin.PostAsJsonAsync("/api/products", setup.ProductRequest("MIN-3") with { LocationLevels = [new(store.Id, 10, 2)] }, Ct);
        using var negative = await admin.PostAsJsonAsync("/api/products", setup.ProductRequest("MIN-4") with { LocationLevels = [new(store.Id, -1, 2)] }, Ct);
        using var twice = await admin.PostAsJsonAsync("/api/products", setup.ProductRequest("MIN-5") with { LocationLevels = [new(store.Id, 1, 2), new(store.Id, 3, 4)] }, Ct);
        using var cleared = await admin.PutAsJsonAsync($"/api/products/{product.Id}", setup.ProductRequest("MIN-1") with { LocationLevels = [new(store.Id, 6, null)] }, Ct);
        var reduced = await cleared.Content.ReadFromJsonAsync<ProductSummary>(Ct);

        Assert.Equal(2, product.LocationLevels.Count);
        Assert.Contains(product.LocationLevels, l => l.BranchId == store.Id && l.Min == 5 && l.Max == 20);
        Assert.Contains(product.LocationLevels, l => l.BranchId == warehouse.Id && l.Min is null && l.Max == 100.5m);
        await BranchTests.AssertValidationAsync(unknown, "locationLevels");
        await BranchTests.AssertValidationAsync(inverted, "locationLevels");
        await BranchTests.AssertValidationAsync(negative, "locationLevels");
        await BranchTests.AssertValidationAsync(twice, "locationLevels");
        Assert.Equal([new LocationLevel(store.Id, 6, null)], reduced!.LocationLevels);
    }

    [Fact]
    public async Task A_card_under_a_base_code_takes_its_category_and_cannot_name_another()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var other = await admin.CreateCategoryAsync();
        var baseCode = await admin.PostAsync<BaseCodeSummary>("/api/base-codes", new SaveBaseCodeRequest("6004", setup.Category.Id));

        var product = await admin.CreateProductAsync(setup.ProductRequest("6004 ZZ C3") with { CategoryId = null, BaseCodeId = baseCode.Id });
        using var mismatch = await admin.PostAsJsonAsync("/api/products", setup.ProductRequest("6004 2RS") with { CategoryId = other.Id, BaseCodeId = baseCode.Id }, Ct);
        using var unknownBase = await admin.PostAsJsonAsync("/api/products", setup.ProductRequest("X") with { BaseCodeId = Guid.NewGuid() }, Ct);

        Assert.Equal(setup.Category.Id, product.CategoryId);
        Assert.Equal(baseCode.Id, product.BaseCodeId);
        await BranchTests.AssertValidationAsync(mismatch, "baseCodeId");
        await BranchTests.AssertValidationAsync(unknownBase, "baseCodeId");
    }

    [Fact]
    public async Task Required_fields_and_references_are_checked()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();

        using var noDesignation = await admin.PostAsJsonAsync("/api/products", setup.ProductRequest(" . - "), Ct);
        using var longDesignation = await admin.PostAsJsonAsync("/api/products", setup.ProductRequest(new string('6', 101)), Ct);
        using var noCategory = await admin.PostAsJsonAsync("/api/products", setup.ProductRequest("K1") with { CategoryId = null }, Ct);
        using var unknownCategory = await admin.PostAsJsonAsync("/api/products", setup.ProductRequest("K2") with { CategoryId = Guid.NewGuid() }, Ct);
        using var unknownBrand = await admin.PostAsJsonAsync("/api/products", setup.ProductRequest("K3") with { BrandId = Guid.NewGuid() }, Ct);
        using var unknownUnit = await admin.PostAsJsonAsync("/api/products", setup.ProductRequest("K4") with { UnitId = Guid.NewGuid() }, Ct);
        using var tracking = await admin.PostAsJsonAsync("/api/products", setup.ProductRequest("K5") with { TrackingType = (TrackingType)7 }, Ct);
        using var longName = await admin.PostAsJsonAsync("/api/products", setup.ProductRequest("K6", new string('a', 201)), Ct);

        await BranchTests.AssertValidationAsync(noDesignation, "designation");
        await BranchTests.AssertValidationAsync(longDesignation, "designation");
        await BranchTests.AssertValidationAsync(noCategory, "categoryId");
        await BranchTests.AssertValidationAsync(unknownCategory, "categoryId");
        await BranchTests.AssertValidationAsync(unknownBrand, "brandId");
        await BranchTests.AssertValidationAsync(unknownUnit, "unitId");
        await BranchTests.AssertValidationAsync(tracking, "trackingType");
        await BranchTests.AssertValidationAsync(longName, "name");
    }

    [Fact]
    public async Task A_category_prefix_cannot_change_once_the_category_has_cards()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var empty = await admin.CreateCategoryAsync();
        await admin.CreateProductAsync(setup.ProductRequest("PRE-1"));

        using var locked = await admin.PutAsJsonAsync($"/api/categories/{setup.Category.Id}", new SaveCategoryRequest(setup.Category.Name, CatalogTestData.NewPrefix()), Ct);
        using var renamed = await admin.PutAsJsonAsync($"/api/categories/{setup.Category.Id}", new SaveCategoryRequest("Yeni ad", setup.Category.CodePrefix.ToLowerInvariant()), Ct);
        using var free = await admin.PutAsJsonAsync($"/api/categories/{empty.Id}", new SaveCategoryRequest(empty.Name, CatalogTestData.NewPrefix()), Ct);

        await BranchTests.AssertValidationAsync(locked, "codePrefix");
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        Assert.Equal(HttpStatusCode.OK, free.StatusCode);
    }

    [Fact]
    public async Task Searching_finds_by_normalized_code_internal_code_name_and_barcode_and_filters_by_category_and_brand()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var otherBrand = await admin.CreateBrandAsync();
        var token = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var barcode = "868" + Guid.NewGuid().ToString("N")[..9];
        var product = await admin.CreateProductAsync(setup.ProductRequest($"{token} 6204-2RSH", $"Rulman {token}") with { Barcodes = [barcode] });
        var sibling = await admin.CreateProductAsync(setup.ProductRequest($"{token} 6205") with { BrandId = otherBrand.Id });

        var byDesignation = await SearchAsync(admin, $"{token.ToLowerInvariant()}-6204 2rsh");
        var byInternalCode = await SearchAsync(admin, product.InternalCode.ToLowerInvariant());
        var byName = await SearchAsync(admin, $"rulman {token}");
        var byBarcode = await SearchAsync(admin, barcode);
        var all = await SearchAsync(admin, token);
        var byBrand = await admin.GetFromJsonAsync<List<ProductSummary>>($"/api/products?q={token}&brandId={otherBrand.Id}", Ct);
        var byCategory = await admin.GetFromJsonAsync<List<ProductSummary>>($"/api/products?categoryId={setup.Category.Id}", Ct);
        var elsewhere = await admin.GetFromJsonAsync<List<ProductSummary>>($"/api/products?q={token}&categoryId={Guid.NewGuid()}", Ct);

        Assert.Equal([product.Id], byDesignation.Select(p => p.Id));
        Assert.Contains(byInternalCode, p => p.Id == product.Id);
        Assert.Equal([product.Id], byName.Select(p => p.Id));
        Assert.Equal([product.Id], byBarcode.Select(p => p.Id));
        Assert.Equal(2, all.Count);
        Assert.Equal([sibling.Id], byBrand!.Select(p => p.Id));
        Assert.Equal(2, byCategory!.Count);
        Assert.Empty(elsewhere!);
    }

    [Fact]
    public async Task Searching_with_a_slash_code_does_not_confuse_it_with_the_code_without()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var slash = await admin.CreateProductAsync(setup.ProductRequest("62/22"));
        var plain = await admin.CreateProductAsync(setup.ProductRequest("6222"));

        var bySlash = await admin.GetFromJsonAsync<List<ProductSummary>>($"/api/products?q={Uri.EscapeDataString("62/22")}&categoryId={setup.Category.Id}", Ct);
        var byPlain = await admin.GetFromJsonAsync<List<ProductSummary>>($"/api/products?q=6222&categoryId={setup.Category.Id}", Ct);

        Assert.Equal("62/22", slash.NormalizedDesignation);
        Assert.Equal("6222", plain.NormalizedDesignation);
        Assert.Equal([slash.Id], bySlash!.Select(p => p.Id));
        Assert.Equal([plain.Id], byPlain!.Select(p => p.Id));
    }

    [Fact]
    public async Task An_unknown_card_is_not_found()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();

        using var get = await admin.GetAsync($"/api/products/{Guid.NewGuid()}", Ct);
        using var put = await admin.PutAsJsonAsync($"/api/products/{Guid.NewGuid()}", setup.ProductRequest("YOK"), Ct);

        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, put.StatusCode);
    }

    [Fact]
    public async Task Viewing_needs_the_view_permission_and_changing_needs_the_manage_permission()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var product = await admin.CreateProductAsync(setup.ProductRequest("IZIN-1"));
        var (_, viewer) = await factory.SignedInWithAsync(admin, "urun.gorur", CatalogPermissions.ProductsView);
        var (_, manager) = await factory.SignedInWithAsync(admin, "urun.yoneten", CatalogPermissions.ProductsView, CatalogPermissions.ProductsManage);
        var (_, nobody) = await factory.SignedInWithAsync(admin, "urun.hicbir");
        using var viewerClient = viewer;
        using var managerClient = manager;
        using var nobodyClient = nobody;

        using var viewerGet = await viewer.GetAsync($"/api/products/{product.Id}", Ct);
        using var viewerCreate = await viewer.PostAsJsonAsync("/api/products", setup.ProductRequest("IZIN-2"), Ct);
        using var viewerUpdate = await viewer.PutAsJsonAsync($"/api/products/{product.Id}", setup.ProductRequest("IZIN-1"), Ct);
        using var managerCreate = await manager.PostAsJsonAsync("/api/products", setup.ProductRequest("IZIN-3"), Ct);
        using var nobodyList = await nobody.GetAsync("/api/products", Ct);

        Assert.Equal(HttpStatusCode.OK, viewerGet.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, viewerCreate.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, viewerUpdate.StatusCode);
        Assert.Equal(HttpStatusCode.Created, managerCreate.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, nobodyList.StatusCode);
    }

    [Fact]
    public async Task The_counter_table_gives_each_category_one_row_and_the_internal_code_index_is_unique()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        await admin.CreateProductAsync(setup.ProductRequest("CNT-1"));

        var connectionString = factory.Services.GetRequiredService<IConfiguration>().GetConnectionString("Otomasyon");
        await using var connection = new Microsoft.Data.SqlClient.SqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT LastNumber FROM catalog.CategoryCounters WHERE CategoryId = '{setup.Category.Id}'";
        var last = (int)(await command.ExecuteScalarAsync(Ct))!;

        Assert.Equal(1, last);
        Assert.Matches(new Regex("^[A-Z][A-Z0-9]{1,5}-000001$"), (await SearchAsync(admin, "CNT-1")).Single().InternalCode);
    }

    private static async Task<List<ProductSummary>> SearchAsync(HttpClient client, string text) =>
        (await client.GetFromJsonAsync<List<ProductSummary>>($"/api/products?q={Uri.EscapeDataString(text)}", Ct))!;
}

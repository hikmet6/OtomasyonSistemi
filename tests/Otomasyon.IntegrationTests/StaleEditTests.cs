using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Two people open the same record; the first saves, the second is refused with 409 and the first one's change stands
/// (as for product cards, belt profiles and the rest). A save without a version is still taken.
/// </summary>
public sealed class StaleEditTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_party()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var card = await admin.CreatePartyAsync(isSupplier: true);

        await AssertGuardedAsync(
            admin, $"/api/parties/{card.Id}", async () => (await GetAsync<PartySummary>(admin, $"/api/parties/{card.Id}")).Then(p => (p.Title, p.RowVersion)),
            (title, version) => new SavePartyRequest(title, PartyKind.Company, IsSupplier: true, RowVersion: version), "Cari kartı");
    }

    [Fact]
    public async Task A_contact_person()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var party = (await admin.CreatePartyAsync(isSupplier: false)).Id;
        var person = await admin.CreateContactAsync(party);

        await AssertGuardedAsync(
            admin, $"{CrmTestData.Contacts(party)}/{person.Id}", async () => Assert.Single(await admin.ContactsAsync(party)).Then(c => (c.FullName, c.RowVersion)),
            (name, version) => new SaveContactRequest(name, RowVersion: version), "İlgili kişi");
    }

    /// <summary>Also of two people who open the empty form.</summary>
    [Fact]
    public async Task The_discounts_of_a_customer()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var address = $"/api/crm/parties/{(await admin.CreatePartyAsync(isSupplier: false)).Id}/discounts";

        await AssertGuardedAsync(
            admin, address, async () => (await admin.GetFromJsonAsync<CustomerDiscountsInfo>(address, Ct))!.Then(d => (d.GeneralPercent?.ToString("0") ?? string.Empty, d.RowVersion)),
            (percent, version) => new SaveCustomerDiscountsRequest(decimal.Parse(percent), RowVersion: version), "Müşterinin iskontoları", ["5", "6", "7"]);
    }

    [Fact]
    public async Task An_activity()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var party = (await admin.CreatePartyAsync(isSupplier: false)).Id;
        var made = await admin.CreateActivityAsync(party);

        await AssertGuardedAsync(
            admin, $"{CrmTestData.Activities(party)}/{made.Id}", async () => Assert.Single((await admin.ActivitiesAsync(party)).Items).Then(a => (a.Text, a.RowVersion)),
            (text, version) => new SaveActivityRequest(ActivityKind.Note, made.OccurredAt, text, RowVersion: version), "Aktivite");
    }

    [Fact]
    public async Task The_draft_of_a_quote()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var form = QuoteTestData.Form(await admin.CreateCustomerAsync());
        var made = await admin.CreateQuoteAsync(form);

        await AssertGuardedAsync(
            admin, QuoteTestData.Draft(made.Id), async () => (await admin.QuoteAsync(made.Id)).Current.Then(r => (r.Subject!, r.RowVersion)),
            (subject, version) => form with { Subject = subject, RowVersion = version }, "Teklif", then: "son halini okuyun");
    }

    [Fact]
    public async Task The_company()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        await AssertGuardedAsync(
            admin, "/api/company", async () => (await GetAsync<CompanyDetails>(admin, "/api/company")).Then(c => (c.Name, c.RowVersion)),
            (name, version) => new SaveCompanyRequest(name, RowVersion: version), "Firma bilgileri");
    }

    [Fact]
    public async Task A_unit()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var unit = await admin.CreateUnitAsync();

        await AssertGuardedAsync(
            admin, $"/api/units/{unit.Id}", async () => (await ListedAsync<UnitSummary>(admin, "/api/units", u => u.Id == unit.Id)).Then(u => (u.Name, u.RowVersion)),
            (name, version) => new SaveUnitRequest(name, "ad", RowVersion: version), "Birim");
    }

    [Fact]
    public async Task A_brand()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var brand = await admin.CreateBrandAsync();

        await AssertGuardedAsync(
            admin, $"/api/brands/{brand.Id}", async () => (await ListedAsync<BrandSummary>(admin, "/api/brands", b => b.Id == brand.Id)).Then(b => (b.Name, b.RowVersion)),
            (name, version) => new SaveBrandRequest(name, RowVersion: version), "Marka");
    }

    [Fact]
    public async Task A_category()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await admin.CreateCategoryAsync();

        await AssertGuardedAsync(
            admin, $"/api/categories/{category.Id}", async () => (await CategoryAsync(admin, category.Id)).Then(c => (c.Name, c.RowVersion)),
            (name, version) => new SaveCategoryRequest(name, category.CodePrefix, RowVersion: version), "Kategori");
    }

    /// <summary>The template is part of the card: the second save would put a removed attribute back or drop a new one.</summary>
    [Fact]
    public async Task A_category_whose_template_alone_was_changed()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await admin.CreateCategoryAsync(attributes: [new(null, "İç çap", "mm", AttributeValueType.Number, true, true)]);
        SaveCategoryRequest Request(string unit, byte[]? version) => new(
            category.Name, category.CodePrefix, Attributes: [new(category.Attributes[0].Id, "İç çap", unit, AttributeValueType.Number, true, true)], RowVersion: version);

        await AssertGuardedAsync(
            admin, $"/api/categories/{category.Id}", async () => (await CategoryAsync(admin, category.Id)).Then(c => (c.Attributes[0].Unit!, c.RowVersion)),
            Request, "Kategori", ["cm", "dm", "inç"]);

        // An attribute the first one removed: the second is told about the change, not that the attribute is not the category's.
        var opened = (await CategoryAsync(admin, category.Id)).RowVersion;
        using var removed = await admin.PutAsJsonAsync($"/api/categories/{category.Id}", new SaveCategoryRequest(category.Name, category.CodePrefix, RowVersion: opened), Ct);
        using var second = await admin.PutAsJsonAsync($"/api/categories/{category.Id}", Request("m", opened), Ct);
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        await AssertStaleAsync(second, "Kategori");
        Assert.Empty((await CategoryAsync(admin, category.Id)).Attributes);
    }

    [Fact]
    public async Task A_base_code()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await admin.CreateCategoryAsync(attributes: [new(null, "İç çap", "mm", AttributeValueType.Number, true, true)]);
        var attribute = category.Attributes[0].Id;
        var baseCode = await admin.PostAsync<BaseCodeSummary>("/api/base-codes", new SaveBaseCodeRequest("6204", category.Id, [new(attribute, 20, null)]));
        Task<BaseCodeSummary> ReadAsync() => GetAsync<BaseCodeSummary>(admin, $"/api/base-codes/{baseCode.Id}");

        await AssertGuardedAsync(
            admin, $"/api/base-codes/{baseCode.Id}", async () => (await ReadAsync()).Then(b => (b.Code, b.RowVersion)),
            (code, version) => new SaveBaseCodeRequest(code, category.Id, [new(attribute, 20, null)], version), "Ana kod", ["6205", "6206", "6207"]);

        // Only a value: it is another row, and the base code's own version must still move.
        await AssertGuardedAsync(
            admin, $"/api/base-codes/{baseCode.Id}", async () => (await ReadAsync()).Then(b => ($"{b.Values[0].NumberValue:0}", b.RowVersion)),
            (value, version) => new SaveBaseCodeRequest("6207", category.Id, [new(attribute, decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture), null)], version),
            "Ana kod", ["25", "30", "35"]);
    }

    /// <summary>What the system itself writes about a category's cards is no edit of the category, brand, unit or base code.</summary>
    [Fact]
    public async Task Opening_cards_does_not_make_the_windows_of_their_definitions_stale()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var baseCode = await admin.PostAsync<BaseCodeSummary>("/api/base-codes", new SaveBaseCodeRequest("6301", setup.Category.Id));
        await admin.CreateProductAsync(setup.ProductRequest("6301 ZZ") with { BaseCodeId = baseCode.Id });
        await admin.CreateProductAsync(setup.ProductRequest("6302 ZZ"));

        Assert.DoesNotContain(null, new[] { setup.Category.RowVersion, setup.Brand.RowVersion, setup.Unit.RowVersion, baseCode.RowVersion });
        Assert.Equal(setup.Category.RowVersion, (await CategoryAsync(admin, setup.Category.Id)).RowVersion);
        Assert.Equal(setup.Brand.RowVersion, (await ListedAsync<BrandSummary>(admin, "/api/brands", b => b.Id == setup.Brand.Id)).RowVersion);
        Assert.Equal(setup.Unit.RowVersion, (await ListedAsync<UnitSummary>(admin, "/api/units", u => u.Id == setup.Unit.Id)).RowVersion);
        Assert.Equal(baseCode.RowVersion, (await GetAsync<BaseCodeSummary>(admin, $"/api/base-codes/{baseCode.Id}")).RowVersion);
    }

    [Fact]
    public async Task A_location()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await admin.CreateBranchAsync();

        await AssertGuardedAsync(
            admin, $"/api/branches/{branch.Id}", async () => (await ListedAsync<BranchInfo>(admin, "/api/branches", b => b.Id == branch.Id)).Then(b => (b.Name, b.RowVersion)),
            (name, version) => new UpdateBranchRequest(name, BranchType.Warehouse, RowVersion: version), "Lokasyon");
    }

    [Fact]
    public async Task A_shelf()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await admin.CreateBranchAsync();
        var bin = await admin.PostAsync<BinInfo>($"/api/branches/{branch.Id}/bins", new CreateBinRequest("AA01"));

        await AssertGuardedAsync(
            admin, $"/api/bins/{bin.Id}", async () => (await GetAsync<BinInfo>(admin, $"/api/bins/{bin.Id}")).Then(b => (b.Note!, b.RowVersion)),
            (note, version) => new UpdateBinRequest("AA01", note, true, version), "Raf");
    }

    /// <summary>A count writes its lock on the shelf's row, which is why the shelf has a token of its own instead of the row's.</summary>
    [Fact]
    public async Task A_count_that_locks_and_frees_a_shelf_does_not_make_its_window_stale()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await admin.CreateBranchAsync();
        var bin = await admin.PostAsync<BinInfo>($"/api/branches/{branch.Id}/bins", new CreateBinRequest("AA01"));

        using var started = await admin.PostAsJsonAsync("/api/counts", new StartCountRequest(Guid.NewGuid().ToString("N"), bin.Id), Ct);
        Assert.True(started.IsSuccessStatusCode, await started.Content.ReadAsStringAsync(Ct));
        Assert.True((await GetAsync<BinInfo>(admin, $"/api/bins/{bin.Id}")).CountLocked);
        using var saved = await admin.PutAsJsonAsync($"/api/bins/{bin.Id}", new UpdateBinRequest("AA01", "kapı yanı", true, bin.RowVersion), Ct);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        var opened = (await saved.Content.ReadFromJsonAsync<BinInfo>(Ct))!;
        using var cancelled = await admin.PostAsJsonAsync($"/api/counts/{(await started.Content.ReadFromJsonAsync<CountDetail>(Ct))!.Header.Id}/cancel", new CancelCountRequest(), Ct);
        Assert.True(cancelled.IsSuccessStatusCode, await cancelled.Content.ReadAsStringAsync(Ct));
        Assert.False((await GetAsync<BinInfo>(admin, $"/api/bins/{bin.Id}")).CountLocked);
        using var after = await admin.PutAsJsonAsync($"/api/bins/{bin.Id}", new UpdateBinRequest("AA02", null, true, opened.RowVersion), Ct);
        Assert.Equal(HttpStatusCode.OK, after.StatusCode);
    }

    [Fact]
    public async Task A_storage_condition()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var condition = await admin.PostAsync<StorageConditionInfo>("/api/stock/conditions", new SaveStorageConditionRequest(ShortName(), 50));

        await AssertGuardedAsync(
            admin, $"/api/stock/conditions/{condition.Id}",
            async () => (await ListedAsync<StorageConditionInfo>(admin, "/api/stock/conditions", c => c.Id == condition.Id)).Then(c => (c.Name, c.RowVersion)),
            (name, version) => new SaveStorageConditionRequest(name, 50, RowVersion: version), "Muhafaza durumu", [ShortName(), ShortName(), ShortName()]);
    }

    /// <summary>The window of the old default still shows its mark: saving it would take the default back without a word.</summary>
    [Fact]
    public async Task A_storage_condition_that_lost_the_default_to_another_one()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var old = await ListedAsync<StorageConditionInfo>(admin, "/api/stock/conditions", c => c.IsDefault);
        var next = await admin.PostAsync<StorageConditionInfo>("/api/stock/conditions", new SaveStorageConditionRequest(ShortName(), 51, IsDefault: true));

        using var second = await admin.PutAsJsonAsync(
            $"/api/stock/conditions/{old.Id}", new SaveStorageConditionRequest(old.Name, old.Priority, IsDefault: true, RowVersion: old.RowVersion), Ct);

        await AssertStaleAsync(second, "Muhafaza durumu");
        Assert.Equal(next.Id, (await ListedAsync<StorageConditionInfo>(admin, "/api/stock/conditions", c => c.IsDefault)).Id);
    }

    [Fact]
    public async Task A_reason()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var reason = await admin.PostAsync<StockReasonInfo>("/api/stock/reasons", new SaveStockReasonRequest(ShortName(), StockReasonScope.Waste));

        await AssertGuardedAsync(
            admin, $"/api/stock/reasons/{reason.Id}",
            async () => (await ListedAsync<StockReasonInfo>(admin, "/api/stock/reasons?includeInactive=true", r => r.Id == reason.Id)).Then(r => (r.Name, r.RowVersion)),
            (name, version) => new SaveStockReasonRequest(name, StockReasonScope.Waste, RowVersion: version), "Gerekçe");
    }

    [Fact]
    public async Task A_card_exception()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var (a, b) = (await admin.CreateProductAsync(setup.ProductRequest("6204")), await admin.CreateProductAsync(setup.ProductRequest("6205")));
        var pair = await admin.PostAsync<EquivalenceOverrideSummary>("/api/equivalence/overrides", new SaveEquivalenceOverrideRequest(a.Id, b.Id, EquivalenceOverrideKind.Equivalent));

        await AssertGuardedAsync(
            admin, $"/api/equivalence/overrides/{pair.Id}",
            async () => (await ListedAsync<EquivalenceOverrideSummary>(admin, $"/api/equivalence/overrides?productId={a.Id}", o => o.Id == pair.Id)).Then(o => (o.Note!, o.RowVersion)),
            (note, version) => new SaveEquivalenceOverrideRequest(a.Id, b.Id, EquivalenceOverrideKind.Conditional, note, version), "İstisna");
    }

    [Fact]
    public async Task A_base_code_pair()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await admin.CreateCategoryAsync();
        foreach (var kind in new[] { BaseCodeAliasKind.Full, BaseCodeAliasKind.Conditional })
        {
            var from = $"68{(int)kind}6";
            var alias = await admin.PostAsync<BaseCodeAliasSummary>("/api/equivalence/base-aliases", new SaveBaseCodeAliasRequest(category.Id, from, "X1", kind));

            await AssertGuardedAsync(
                admin, $"/api/equivalence/base-aliases/{alias.Id}",
                async () => (await ListedAsync<BaseCodeAliasSummary>(admin, $"/api/equivalence/base-aliases?categoryId={category.Id}", x => x.Id == alias.Id)).Then(x => (x.ToCode, x.RowVersion)),
                (to, version) => new SaveBaseCodeAliasRequest(category.Id, from, to, kind, null, version), "Ana kod eşi", [$"A{from}", $"B{from}", $"C{from}"]);
        }
    }

    [Fact]
    public async Task A_base_code_rule()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await admin.CreateCategoryAsync();
        var rule = await admin.PostAsync<BaseCodeRuleSummary>("/api/equivalence/base-rules", new SaveBaseCodeRuleRequest(category.Id, "68##", "618##"));

        await AssertGuardedAsync(
            admin, $"/api/equivalence/base-rules/{rule.Id}",
            async () => (await ListedAsync<BaseCodeRuleSummary>(admin, $"/api/equivalence/base-rules?categoryId={category.Id}", x => x.Id == rule.Id)).Then(x => (x.ToPattern, x.RowVersion)),
            (to, version) => new SaveBaseCodeRuleRequest(category.Id, "68##", to, null, version), "Kural", ["619##", "620##", "621##"]);
    }

    /// <summary>The window is told about the change, not about a rule its data breaks (ADR 0028).</summary>
    [Theory]
    [InlineData("Profil")]
    [InlineData("Sözlük kaydı")]
    [InlineData("Grup")]
    [InlineData("Kart")]
    public async Task A_stale_window_that_also_breaks_a_rule_hears_of_the_change(string subject)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (url, first, broken) = await OpenedAsync();

        using var saved = await admin.PutAsJsonAsync(url, first, Ct);
        Assert.True(saved.StatusCode == HttpStatusCode.OK, await saved.Content.ReadAsStringAsync(Ct));
        using var refused = await admin.PutAsJsonAsync(url, broken, Ct);
        await AssertStaleAsync(refused, subject);

        async Task<(string Url, object First, object Broken)> OpenedAsync()
        {
            switch (subject)
            {
                case "Profil":
                    var profile = new SaveBeltProfileRequest(CatalogTestData.NewProfileCode(), BeltKind.Narrow, BeltStructure.Plain, 22, 18, BeltLengthType.Lw, 56.5m, 94);
                    var openedProfile = await admin.CreateBeltProfileAsync(profile);
                    profile = profile with { RowVersion = openedProfile.RowVersion };
                    return ($"/api/belt-profiles/{openedProfile.Id}", profile with { Note = "İlk" }, profile with { TopWidthMm = 0 });
                case "Sözlük kaydı":
                    var affix = EquivalenceTestData.Affix("W44", (await admin.CreateCategoryAsync()).Id);
                    var openedAffix = await admin.CreateAffixAsync(affix);
                    affix = affix with { RowVersion = openedAffix.RowVersion };
                    return ($"/api/affixes/{openedAffix.Id}", affix with { Description = "İlk" }, affix with { Token = "" });
                case "Grup":
                    var group = new SaveEquivalenceGroupRequest(CatalogTestData.NewName("Grup"));
                    var openedGroup = await admin.PostAsync<EquivalenceGroupSummary>("/api/equivalence/groups", group);
                    group = group with { RowVersion = openedGroup.RowVersion };
                    return ($"/api/equivalence/groups/{openedGroup.Id}", group with { Note = "İlk" }, group with { Name = "" });
                default:
                    var card = (await admin.CreateSetupAsync()).ProductRequest("6204");
                    var openedCard = await admin.CreateProductAsync(card);
                    card = card with { RowVersion = openedCard.RowVersion };
                    return ($"/api/products/{openedCard.Id}", card with { Note = "İlk" }, card with { Designation = "" });
            }
        }
    }

    /// <summary>Stock that came meanwhile locks the card's units; a window opened before another change hears of the change first.</summary>
    [Fact]
    public async Task A_stale_card_whose_units_stock_has_locked_hears_of_the_change()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var request = new SaveProductRequest(world.Grease.Id, null, world.Brand.Id, "KİLİT-1", null, world.Piece.Id);
        var card = await world.Admin.CreateProductAsync(request);
        await world.ReceiveAsync(card.Id, "AA01", 1);
        using var first = await world.Admin.PutAsJsonAsync($"/api/products/{card.Id}", request with { Note = "İlk", RowVersion = card.RowVersion }, Ct);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        using var second = await world.Admin.PutAsJsonAsync($"/api/products/{card.Id}", request with { UnitId = world.Metre.Id, RowVersion = card.RowVersion }, Ct);

        await AssertStaleAsync(second, "Kart");
    }

    /// <summary>
    /// Both read, the first saves, the second is refused and changes nothing; whoever opens it again can save, and so can a
    /// request that sends no version (an open old tab, the Excel import).
    /// </summary>
    private static async Task AssertGuardedAsync(
        HttpClient client, string url, Func<Task<(string Value, byte[]? Version)>> read, Func<string, byte[]?, object> request, string subject, string[]? values = null, string then = "yeniden açın")
    {
        values ??= [CatalogTestData.NewName("İlk"), CatalogTestData.NewName("İkinci"), CatalogTestData.NewName("Son")];
        var (_, opened) = await read();
        Assert.NotNull(opened);

        using var first = await client.PutAsJsonAsync(url, request(values[0], opened), Ct);
        Assert.True(first.StatusCode == HttpStatusCode.OK, await first.Content.ReadAsStringAsync(Ct));
        using var second = await client.PutAsJsonAsync(url, request(values[1], opened), Ct);
        await AssertStaleAsync(second, subject, then);
        var (stands, current) = await read();
        Assert.Equal(values[0], stands);

        using var reopened = await client.PutAsJsonAsync(url, request(values[2], current), Ct);
        Assert.True(reopened.StatusCode == HttpStatusCode.OK, await reopened.Content.ReadAsStringAsync(Ct));
        using var without = await client.PutAsJsonAsync(url, request(values[1], null), Ct);
        Assert.True(without.StatusCode == HttpStatusCode.OK, await without.Content.ReadAsStringAsync(Ct));
        Assert.Equal(values[1], (await read()).Value);
        using var last = await client.PutAsJsonAsync(url, request(values[2], (await read()).Version), Ct);
        Assert.True(last.StatusCode == HttpStatusCode.OK, await last.Content.ReadAsStringAsync(Ct));
    }

    internal static async Task AssertStaleAsync(HttpResponseMessage response, string subject, string then = "yeniden açın")
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Conflict, $"{(int)response.StatusCode}: {body}");
        Assert.Contains(
            $"{subject} siz düzenlerken başka biri tarafından değiştirildi; {then}.",
            System.Text.Json.JsonDocument.Parse(body).RootElement.GetProperty("detail").GetString(), StringComparison.Ordinal);
    }

    private static string ShortName() => $"D {Guid.NewGuid().ToString("N")[..12]}";

    private static async Task<T> GetAsync<T>(HttpClient client, string url) => (await client.GetFromJsonAsync<T>(url, Ct))!;

    private static async Task<T> ListedAsync<T>(HttpClient client, string url, Func<T, bool> which) => (await GetAsync<List<T>>(client, url)).Single(which);

    private static Task<CategorySummary> CategoryAsync(HttpClient client, Guid id) => ListedAsync<CategorySummary>(client, "/api/categories", c => c.Id == id);
}

internal static class StaleEditReading
{
    public static TResult Then<T, TResult>(this T value, Func<T, TResult> read) => read(value);
}

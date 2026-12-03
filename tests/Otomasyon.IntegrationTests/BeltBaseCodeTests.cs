using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.IntegrationTests;

public sealed class BeltBaseCodeTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_category_keeps_its_code_scheme()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        var belt = await admin.CreateCategoryAsync(scheme: CodeScheme.Belt);
        var standard = await admin.CreateCategoryAsync();
        var listed = (await admin.GetFromJsonAsync<List<CategorySummary>>("/api/categories", Ct))!;

        Assert.Equal(CodeScheme.Belt, belt.CodeScheme);
        Assert.Equal(CodeScheme.Standard, standard.CodeScheme);
        Assert.Equal(CodeScheme.Belt, listed.Single(c => c.Id == belt.Id).CodeScheme);
    }

    [Fact]
    public async Task An_unknown_code_scheme_is_refused()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        using var response = await admin.PostAsJsonAsync(
            "/api/categories", new SaveCategoryRequest(CatalogTestData.NewName("Kategori"), CatalogTestData.NewPrefix(), CodeScheme: (CodeScheme)7), Ct);

        await BranchTests.AssertValidationAsync(response, "codeScheme");
    }

    [Fact]
    public async Task The_code_scheme_changes_only_while_the_category_has_no_base_code()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var empty = await admin.CreateCategoryAsync();
        var used = await admin.CreateCategoryAsync();
        await admin.PostAsync<BaseCodeSummary>("/api/base-codes", new SaveBaseCodeRequest("6004", used.Id));

        using var emptyChange = await admin.PutAsJsonAsync(
            $"/api/categories/{empty.Id}", new SaveCategoryRequest(empty.Name, empty.CodePrefix, CodeScheme: CodeScheme.Belt), Ct);
        using var usedChange = await admin.PutAsJsonAsync(
            $"/api/categories/{used.Id}", new SaveCategoryRequest(used.Name, used.CodePrefix, CodeScheme: CodeScheme.Belt), Ct);
        using var usedRename = await admin.PutAsJsonAsync(
            $"/api/categories/{used.Id}", new SaveCategoryRequest(used.Name + " 2", used.CodePrefix), Ct);

        Assert.Equal(HttpStatusCode.OK, emptyChange.StatusCode);
        await BranchTests.AssertValidationAsync(usedChange, "codeScheme");
        Assert.Equal(HttpStatusCode.OK, usedRename.StatusCode);
    }

    [Fact]
    public async Task Spc_5300_lw_and_spc5300_are_the_same_base_code()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var profiles = await ProfilesAsync(admin);
        var category = await admin.CreateCategoryAsync(scheme: CodeScheme.Belt);

        var created = await CreateAsync(admin, category, "SPC 5300 Lw");
        using var compact = await PostAsync(admin, category, "SPC5300");
        using var inside = await PostAsync(admin, category, "SPC 5244 Li");
        using var outside = await PostAsync(admin, category, "spc-5338-la");

        Assert.Equal("SPC 5300 Lw", created.Code);
        Assert.Equal("SPC5300LW", created.CanonicalCode);
        Assert.Empty(created.Values);
        Assert.Equal(new BeltSpecSummary(profiles["SPC"].Id, "SPC", BeltKind.Narrow, 5300, BeltLengthType.Lw, 5244, 5300, 5338, null, null), created.Belt);
        Assert.Contains("zaten var", await CodeErrorAsync(compact), StringComparison.Ordinal);
        Assert.Contains("zaten var", await CodeErrorAsync(inside), StringComparison.Ordinal);
        Assert.Contains("zaten var", await CodeErrorAsync(outside), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_same_belt_written_in_another_length_type_is_turned_into_the_same_base_code()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await ProfilesAsync(admin);
        var category = await admin.CreateCategoryAsync(scheme: CodeScheme.Belt);

        var created = await CreateAsync(admin, category, "B 1390 Lw");
        using var inside = await PostAsync(admin, category, "B 1350 Li");
        var fetched = await admin.GetFromJsonAsync<BaseCodeSummary>($"/api/base-codes/{created.Id}", Ct);

        Assert.Equal("B1350LI", created.CanonicalCode);
        Assert.Equal((1350, BeltLengthType.Li, 1350, 1390, 1419), (fetched!.Belt!.ReferenceLengthMm, fetched.Belt.LengthType!.Value, fetched.Belt.LiMm!.Value, fetched.Belt.LwMm!.Value, fetched.Belt.LaMm!.Value));
        Assert.Contains("zaten var", await CodeErrorAsync(inside), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Poly_v_and_timing_belts_are_read_into_their_parts()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var profiles = await ProfilesAsync(admin);
        var category = await admin.CreateCategoryAsync(scheme: CodeScheme.Belt);

        var polyV = await CreateAsync(admin, category, "6 PK 1200");
        var timing = await CreateAsync(admin, category, "1200-8M-30");
        using var timingAgain = await PostAsync(admin, category, "HTD 1200 8M 30");

        Assert.Equal("6PK1200", polyV.CanonicalCode);
        Assert.Equal(new BeltSpecSummary(profiles["PK"].Id, "PK", BeltKind.PolyV, 1200, null, null, null, null, 6, null), polyV.Belt);
        Assert.Equal("12008M30", timing.CanonicalCode);
        Assert.Equal(new BeltSpecSummary(profiles["8M"].Id, "8M", BeltKind.Timing, 1200, null, null, null, null, null, 30), timing.Belt);
        Assert.Contains("zaten var", await CodeErrorAsync(timingAgain), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("QQ 1350", "profil")]
    [InlineData("B53", "Alternatif Kod")]
    [InlineData("17x1350", "ölçü sorgusu")]
    [InlineData("SPB 1350 Li", "farkı girilmemiş")]
    [InlineData("B 1350 Lx", "uzunluk tipi")]
    [InlineData("SPC", "uzunluğu eksik")]
    public async Task A_belt_code_that_cannot_be_read_is_refused_with_the_reason(string code, string reasonPart)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await ProfilesAsync(admin);
        var category = await admin.CreateCategoryAsync(scheme: CodeScheme.Belt);

        using var response = await PostAsync(admin, category, code);

        Assert.Contains(reasonPart, await CodeErrorAsync(response), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_belt_base_code_takes_no_attribute_values()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await ProfilesAsync(admin);
        var category = await admin.CreateCategoryAsync(
            attributes: [new(null, "Malzeme", null, AttributeValueType.Text, false, false)], scheme: CodeScheme.Belt);

        using var response = await admin.PostAsJsonAsync(
            "/api/base-codes", new SaveBaseCodeRequest("B 1500", category.Id, [new(category.Attributes[0].Id, null, "PU")]), Ct);

        await BranchTests.AssertValidationAsync(response, "values");
    }

    [Fact]
    public async Task A_standard_category_reads_its_codes_as_before()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await ProfilesAsync(admin);
        var category = await admin.CreateCategoryAsync();

        var bearing = await CreateAsync(admin, category, "6004");
        var beltLike = await CreateAsync(admin, category, "SPC 5300 Lw");
        using var dashed = await PostAsync(admin, category, "6-004");

        Assert.Equal("6004", bearing.CanonicalCode);
        Assert.Null(bearing.Belt);
        Assert.Equal("SPC5300LW", beltLike.CanonicalCode);
        Assert.Null(beltLike.Belt);
        await BranchTests.AssertValidationAsync(dashed, "code");
    }

    [Fact]
    public async Task A_passive_profile_takes_no_new_base_code_but_keeps_the_ones_it_has()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await admin.CreateCategoryAsync(scheme: CodeScheme.Belt);
        var profile = await admin.CreateBeltProfileAsync(Narrow(CatalogTestData.NewProfileCode()));
        var existing = await CreateAsync(admin, category, $"{profile.Code} 1000");
        await SaveProfileAsync(admin, profile.Id, Narrow(profile.Code) with { IsActive = false });

        using var added = await PostAsync(admin, category, $"{profile.Code} 1100");
        using var kept = await admin.PutAsJsonAsync($"/api/base-codes/{existing.Id}", new SaveBaseCodeRequest($"{profile.Code} 1000 Lw", category.Id), Ct);

        Assert.Contains("pasif", await CodeErrorAsync(added), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, kept.StatusCode);
    }

    [Fact]
    public async Task A_used_profile_keeps_its_code_kind_length_type_and_offsets_and_is_not_deleted()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await admin.CreateCategoryAsync(scheme: CodeScheme.Belt);
        var request = Narrow(CatalogTestData.NewProfileCode());
        var profile = await admin.CreateBeltProfileAsync(request);
        await CreateAsync(admin, category, $"{profile.Code} 2000");

        using var code = await admin.PutAsJsonAsync($"/api/belt-profiles/{profile.Id}", request with { Code = CatalogTestData.NewProfileCode() }, Ct);
        using var kind = await admin.PutAsJsonAsync($"/api/belt-profiles/{profile.Id}", request with { Kind = BeltKind.Classic }, Ct);
        using var type = await admin.PutAsJsonAsync($"/api/belt-profiles/{profile.Id}", request with { DefaultLengthType = BeltLengthType.Li }, Ct);
        using var effective = await admin.PutAsJsonAsync($"/api/belt-profiles/{profile.Id}", request with { EffectiveOffsetMm = 50 }, Ct);
        using var outer = await admin.PutAsJsonAsync($"/api/belt-profiles/{profile.Id}", request with { OuterOffsetMm = null }, Ct);
        using var delete = await admin.DeleteAsync($"/api/belt-profiles/{profile.Id}", Ct);
        var free = await SaveProfileAsync(admin, profile.Id, request with
        {
            Code = profile.Code.ToLowerInvariant(), Structure = BeltStructure.Cogged, TopWidthMm = 21, HeightMm = 17, IsActive = false, Note = "Pasif",
        });

        await BranchTests.AssertValidationAsync(code, "code");
        await BranchTests.AssertValidationAsync(kind, "kind");
        await BranchTests.AssertValidationAsync(type, "defaultLengthType");
        await BranchTests.AssertValidationAsync(effective, "effectiveOffsetMm");
        await BranchTests.AssertValidationAsync(outer, "outerOffsetMm");
        await BranchTests.AssertValidationAsync(delete, "id");
        Assert.True(free.IsUsed);
        Assert.False(free.IsActive);
        Assert.Equal(21m, free.TopWidthMm);
    }

    [Fact]
    public async Task A_used_profile_gets_its_missing_offsets_once_and_then_keeps_them()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await admin.CreateCategoryAsync(scheme: CodeScheme.Belt);
        var request = Narrow(CatalogTestData.NewProfileCode()) with { EffectiveOffsetMm = null, OuterOffsetMm = null };
        var profile = await admin.CreateBeltProfileAsync(request);
        await CreateAsync(admin, category, $"{profile.Code} 2000");

        var filled = await SaveProfileAsync(admin, profile.Id, request with { EffectiveOffsetMm = 45.5m, OuterOffsetMm = 80 });
        using var changed = await admin.PutAsJsonAsync($"/api/belt-profiles/{profile.Id}", request with { EffectiveOffsetMm = 46, OuterOffsetMm = 80 }, Ct);
        using var cleared = await admin.PutAsJsonAsync($"/api/belt-profiles/{profile.Id}", request with { EffectiveOffsetMm = 45.5m, OuterOffsetMm = null }, Ct);

        Assert.True(filled.IsUsed);
        Assert.Equal(45.5m, filled.EffectiveOffsetMm);
        Assert.Equal(80m, filled.OuterOffsetMm);
        await BranchTests.AssertValidationAsync(changed, "effectiveOffsetMm");
        await BranchTests.AssertValidationAsync(cleared, "outerOffsetMm");
    }

    [Fact]
    public async Task A_belt_base_code_changes_with_its_dimensions_and_loses_them_in_a_standard_category()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await ProfilesAsync(admin);
        var belts = await admin.CreateCategoryAsync(scheme: CodeScheme.Belt);
        var standard = await admin.CreateCategoryAsync();
        var created = await CreateAsync(admin, belts, "SPC 5300");

        using var longer = await admin.PutAsJsonAsync($"/api/base-codes/{created.Id}", new SaveBaseCodeRequest("SPC 5400 Lw", belts.Id), Ct);
        var afterLonger = await longer.Content.ReadFromJsonAsync<BaseCodeSummary>(Ct);
        using var moved = await admin.PutAsJsonAsync($"/api/base-codes/{created.Id}", new SaveBaseCodeRequest("SPC 5400 Lw", standard.Id), Ct);
        var fetched = await admin.GetFromJsonAsync<BaseCodeSummary>($"/api/base-codes/{created.Id}", Ct);

        Assert.Equal("SPC5400LW", afterLonger!.CanonicalCode);
        Assert.Equal(5400, afterLonger.Belt!.ReferenceLengthMm);
        Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        Assert.Equal("SPC5400LW", fetched!.CanonicalCode);
        Assert.Null(fetched.Belt);
    }

    [Theory]
    [InlineData("17x1350")]
    [InlineData("17X1350")]
    [InlineData("17*1350")]
    [InlineData("17×1350")]
    [InlineData("17 x 1350")]
    public async Task A_size_query_finds_the_plain_and_the_cogged_belt_of_that_size_in_base_codes_and_cards(string q)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await ProfilesAsync(admin);
        var belts = await admin.CreateCategoryAsync(scheme: CodeScheme.Belt);
        var setup = await admin.CreateSetupAsync();
        var plain = await CreateAsync(admin, belts, "B 1350 Li");
        var cogged = await CreateAsync(admin, belts, "BX 1350");
        var narrow = await CreateAsync(admin, belts, "SPB 1350");
        var longer = await CreateAsync(admin, belts, "B 1400");
        var plainCard = await admin.CreateProductAsync(BeltCard(setup, plain, "B 1350 Li"));
        var coggedCard = await admin.CreateProductAsync(BeltCard(setup, cogged, "BX 1350 Li"));
        await admin.CreateProductAsync(BeltCard(setup, narrow, "SPB 1350"));
        await admin.CreateProductAsync(BeltCard(setup, longer, "B 1400"));
        await admin.CreateProductAsync(setup.ProductRequest("KYS-17X1350", "Kayış 17x1350 (ölçü adı)"));

        var baseCodes = await GetAsync<BaseCodeSummary>(admin, $"/api/base-codes?categoryId={belts.Id}&q={Uri.EscapeDataString(q)}");
        var cards = await GetAsync<ProductSummary>(admin, $"/api/products?brandId={setup.Brand.Id}&q={Uri.EscapeDataString(q)}");

        Assert.Equal(new[] { plain.Id, cogged.Id }.Order(), baseCodes.Select(b => b.Id).Order());
        Assert.Equal(new[] { plainCard.Id, coggedCard.Id }.Order(), cards.Select(c => c.Id).Order());
    }

    [Theory]
    [InlineData("100x300")]
    [InlineData("100X300")]
    [InlineData("100*300")]
    [InlineData("100×300")]
    [InlineData("100 x 300")]
    public async Task A_size_no_v_belt_profile_has_is_searched_as_text_in_every_spelling(string q)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await ProfilesAsync(admin);
        await admin.CreateBeltProfileAsync(new SaveBeltProfileRequest(CatalogTestData.NewProfileCode(), BeltKind.Timing, TopWidthMm: 100));
        var standard = await admin.CreateCategoryAsync();
        var setup = await admin.CreateSetupAsync();
        string[] codes = ["KUTU 100x300", "KASA 100*300", "KAPAK 100 × 300", "KOVAN 100X300"];
        var baseCodes = new List<Guid>();
        foreach (var code in codes)
        {
            baseCodes.Add((await admin.PostAsync<BaseCodeSummary>("/api/base-codes", new SaveBaseCodeRequest(code, standard.Id))).Id);
        }

        await admin.PostAsync<BaseCodeSummary>("/api/base-codes", new SaveBaseCodeRequest("KUTU 100x400", standard.Id));
        var cards = new List<Guid>
        {
            (await admin.CreateProductAsync(setup.ProductRequest("KTU-1", "Rulman kutusu 100x300"))).Id,
            (await admin.CreateProductAsync(setup.ProductRequest("KTU-2", "Kutu 100 X 300"))).Id,
            (await admin.CreateProductAsync(setup.ProductRequest("KTU-3", "Kapak 100*300"))).Id,
            (await admin.CreateProductAsync(setup.ProductRequest("KTU-4", "Conta 100 × 300"))).Id,
            (await admin.CreateProductAsync(setup.ProductRequest("KTU-100×300"))).Id,
        };
        await admin.CreateProductAsync(setup.ProductRequest("KTU-6", "Kutu 100x400"));

        var foundBaseCodes = await GetAsync<BaseCodeSummary>(admin, $"/api/base-codes?categoryId={standard.Id}&q={Uri.EscapeDataString(q)}");
        var foundCards = await GetAsync<ProductSummary>(admin, $"/api/products?brandId={setup.Brand.Id}&q={Uri.EscapeDataString(q)}");

        Assert.Equal(baseCodes.Order(), foundBaseCodes.Select(b => b.Id).Order());
        Assert.Equal(cards.Order(), foundCards.Select(c => c.Id).Order());
    }

    [Theory]
    [InlineData("SPC5300")]
    [InlineData("SPC 5300 Lw")]
    [InlineData("SPC 5244 Li")]
    [InlineData("spc-5338-la")]
    public async Task A_belt_code_search_finds_the_base_code_and_its_cards_however_the_length_is_written(string q)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await ProfilesAsync(admin);
        var belts = await admin.CreateCategoryAsync(scheme: CodeScheme.Belt);
        var setup = await admin.CreateSetupAsync();
        var spc = await CreateAsync(admin, belts, "SPC 5300 Lw");
        await CreateAsync(admin, belts, "SPC 5400 Lw");
        var card = await admin.CreateProductAsync(BeltCard(setup, spc, "SPC 5300"));

        var baseCodes = await GetAsync<BaseCodeSummary>(admin, $"/api/base-codes?categoryId={belts.Id}&q={Uri.EscapeDataString(q)}");
        var cards = await GetAsync<ProductSummary>(admin, $"/api/products?brandId={setup.Brand.Id}&q={Uri.EscapeDataString(q)}");

        Assert.Equal([spc.Id], baseCodes.Select(b => b.Id));
        Assert.Equal([card.Id], cards.Select(c => c.Id));
    }

    [Fact]
    public async Task Code_text_that_is_no_belt_is_still_searched_as_text()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await ProfilesAsync(admin);
        var belts = await admin.CreateCategoryAsync(scheme: CodeScheme.Belt);
        var spc = await CreateAsync(admin, belts, "SPC 5300 Lw");
        var other = await CreateAsync(admin, belts, "SPB 2000");

        var partial = await GetAsync<BaseCodeSummary>(admin, $"/api/base-codes?categoryId={belts.Id}&q=SPC53");
        var everything = await GetAsync<BaseCodeSummary>(admin, $"/api/base-codes?categoryId={belts.Id}");

        Assert.Equal([spc.Id], partial.Select(b => b.Id));
        Assert.Equal(new[] { spc.Id, other.Id }.Order(), everything.Select(b => b.Id).Order());
        Assert.Equal("SPC 5300 Lw", everything.Single(b => b.Id == spc.Id).Code);
    }

    private static SaveProductRequest BeltCard(CatalogTestData.Setup setup, BaseCodeSummary baseCode, string designation) =>
        new(null, baseCode.Id, setup.Brand.Id, designation, null, setup.Unit.Id);

    private static async Task<List<T>> GetAsync<T>(HttpClient client, string url) =>
        (await client.GetFromJsonAsync<List<T>>(url, Ct))!;

    [Fact]
    public async Task The_preview_reads_a_belt_code_with_its_lengths_in_every_type()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var profiles = await ProfilesAsync(admin);

        var preview = await PreviewAsync(admin, "SPC 5244 Li");
        var implicitType = await PreviewAsync(admin, "SPC5300");

        Assert.Equal(
            new BeltCodePreview(
                BeltParseKind.Code, "SPC5300LW", profiles["SPC"].Id, "SPC", BeltKind.Narrow, true, 5244, BeltLengthType.Li, true,
                5300, BeltLengthType.Lw, 5244, 5300, 5338),
            preview);
        Assert.False(implicitType.LengthTypeExplicit);
        Assert.Equal(BeltLengthType.Lw, implicitType.LengthType);
    }

    [Theory]
    [InlineData("17*1350", BeltParseKind.SizeQuery, null)]
    [InlineData("B53", BeltParseKind.InchDesignation, "Alternatif Kod")]
    [InlineData("QQ 1350", BeltParseKind.Unrecognized, "profil")]
    [InlineData("", BeltParseKind.Unrecognized, "boş")]
    public async Task The_preview_says_what_is_not_a_base_code(string text, BeltParseKind kind, string? messagePart)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await ProfilesAsync(admin);

        var preview = await PreviewAsync(admin, text);

        Assert.Equal(kind, preview.Kind);
        Assert.Null(preview.CanonicalCode);
        if (kind == BeltParseKind.SizeQuery)
        {
            Assert.Equal((17m, 1350), (preview.SizeTopWidthMm!.Value, preview.SizeLengthMm!.Value));
        }
        else
        {
            Assert.Contains(messagePart!, preview.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task The_preview_needs_the_view_permission()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (_, viewer) = await factory.SignedInWithAsync(admin, "onizleme.gorur", CatalogPermissions.ProductsView);
        var (_, nobody) = await factory.SignedInWithAsync(admin, "onizleme.yok");
        using var viewerClient = viewer;
        using var nobodyClient = nobody;

        using var allowed = await viewer.GetAsync("/api/belt-codes/parse?text=B1350", Ct);
        using var refused = await nobody.GetAsync("/api/belt-codes/parse?text=B1350", Ct);

        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
    }

    private static async Task<BeltCodePreview> PreviewAsync(HttpClient client, string text) =>
        (await client.GetFromJsonAsync<BeltCodePreview>($"/api/belt-codes/parse?text={Uri.EscapeDataString(text)}", Ct))!;

    private static SaveBeltProfileRequest Narrow(string code) =>
        new(code, BeltKind.Narrow, BeltStructure.Plain, 20, 16, BeltLengthType.Lw, 60, 100);

    /// <summary>
    /// The standard profiles, loaded once per database, with test offsets (not the real ones) on SPC
    /// (Lw − Li 56, La − Li 94) and B (Lw − Li 40, La − Li 69).
    /// </summary>
    private static async Task<Dictionary<string, BeltProfileSummary>> ProfilesAsync(HttpClient admin)
    {
        using var load = await admin.PostAsync("/api/belt-profiles/load-defaults", null, Ct);
        Assert.Equal(HttpStatusCode.OK, load.StatusCode);
        var profiles = (await admin.GetFromJsonAsync<List<BeltProfileSummary>>("/api/belt-profiles", Ct))!.ToDictionary(p => p.CanonicalCode);
        foreach (var (code, effective, outer) in new[] { ("SPC", 56m, 94m), ("B", 40m, 69m) })
        {
            var profile = profiles[code];
            if (profile.EffectiveOffsetMm != effective || profile.OuterOffsetMm != outer)
            {
                profiles[code] = await SaveProfileAsync(admin, profile.Id, new SaveBeltProfileRequest(
                    profile.Code, profile.Kind, profile.Structure, profile.TopWidthMm, profile.HeightMm, profile.DefaultLengthType,
                    effective, outer, profile.IsActive, profile.Note, profile.EquivalentProfileIds));
            }
        }

        return profiles;
    }

    private static async Task<BeltProfileSummary> SaveProfileAsync(HttpClient admin, Guid id, SaveBeltProfileRequest request)
    {
        using var response = await admin.PutAsJsonAsync($"/api/belt-profiles/{id}", request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<BeltProfileSummary>(Ct))!;
    }

    private static Task<BaseCodeSummary> CreateAsync(HttpClient admin, CategorySummary category, string code) =>
        admin.PostAsync<BaseCodeSummary>("/api/base-codes", new SaveBaseCodeRequest(code, category.Id));

    private static Task<HttpResponseMessage> PostAsync(HttpClient admin, CategorySummary category, string code) =>
        admin.PostAsJsonAsync("/api/base-codes", new SaveBaseCodeRequest(code, category.Id), Ct);

    /// <summary>The Turkish message of the 400 on the <c>code</c> field.</summary>
    private static async Task<string> CodeErrorAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return problem.RootElement.GetProperty("errors").EnumerateObject()
            .Single(e => string.Equals(e.Name, "code", StringComparison.OrdinalIgnoreCase)).Value[0].GetString()!;
    }
}

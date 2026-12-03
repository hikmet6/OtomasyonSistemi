using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.IntegrationTests;

public sealed class BeltProfileTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static SaveBeltProfileRequest Narrow(string code) =>
        new(code, BeltKind.Narrow, BeltStructure.Plain, 22, 18, BeltLengthType.Lw, 56.5m, 94);

    [Fact]
    public async Task A_profile_keeps_its_code_as_written_its_canonical_code_and_its_dimensions()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var code = CatalogTestData.NewProfileCode();

        var created = await admin.CreateBeltProfileAsync(Narrow($" {code.ToLowerInvariant()} ") with { Note = "Dar profil" });
        var fetched = await admin.GetFromJsonAsync<BeltProfileSummary>($"/api/belt-profiles/{created.Id}", Ct);

        Assert.Equal(code.ToLowerInvariant(), fetched!.Code);
        Assert.Equal(code, fetched.CanonicalCode);
        Assert.Equal(BeltKind.Narrow, fetched.Kind);
        Assert.Equal(BeltStructure.Plain, fetched.Structure);
        Assert.Equal(22m, fetched.TopWidthMm);
        Assert.Equal(18m, fetched.HeightMm);
        Assert.Equal(BeltLengthType.Lw, fetched.DefaultLengthType);
        Assert.Equal(56.5m, fetched.EffectiveOffsetMm);
        Assert.Equal(94m, fetched.OuterOffsetMm);
        Assert.Equal("Dar profil", fetched.Note);
        Assert.True(fetched.IsActive);
        Assert.False(fetched.IsUsed);
        Assert.Contains(await ListAsync(admin), p => p.Id == created.Id);
    }

    [Fact]
    public async Task A_canonical_profile_code_is_unique()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var code = CatalogTestData.NewProfileCode();
        await admin.CreateBeltProfileAsync(Narrow(code));

        using var duplicate = await admin.PostAsJsonAsync("/api/belt-profiles", Narrow(code.ToLowerInvariant()), Ct);

        await BranchTests.AssertValidationAsync(duplicate, "code");
    }

    private static readonly Dictionary<string, SaveBeltProfileRequest> BadProfiles = new()
    {
        ["blank code"] = Narrow(" - "),
        ["digits only"] = Narrow("1234"),
        ["symbol"] = Narrow("S+C"),
        ["too long"] = Narrow("ABCDEFGHIJK"),
        ["length type"] = Narrow("LW"),
        ["htd"] = Narrow("HTD"),
        ["kind"] = Narrow("QA1") with { Kind = (BeltKind)9 },
        ["no structure"] = Narrow("QA2") with { Structure = null },
        ["bad structure"] = Narrow("QA3") with { Structure = (BeltStructure)9 },
        ["no type"] = Narrow("QA4") with { DefaultLengthType = null },
        ["zero width"] = Narrow("QA5") with { TopWidthMm = 0 },
        ["huge height"] = Narrow("QA6") with { HeightMm = 10000 },
        ["huge offset"] = Narrow("QA7") with { EffectiveOffsetMm = 10000 },
        ["long note"] = Narrow("QA8") with { Note = new string('n', 201) },
        ["timing type"] = new("QA9", BeltKind.Timing, DefaultLengthType: BeltLengthType.Li),
        ["poly-v offset"] = new("QB1", BeltKind.PolyV, OuterOffsetMm: 10),
        ["unknown pair"] = Narrow("QB2") with { EquivalentProfileIds = [Guid.NewGuid()] },
    };

    [Theory]
    [InlineData("blank code", "code")]
    [InlineData("digits only", "code")]
    [InlineData("symbol", "code")]
    [InlineData("too long", "code")]
    [InlineData("length type", "code")]
    [InlineData("htd", "code")]
    [InlineData("kind", "kind")]
    [InlineData("no structure", "structure")]
    [InlineData("bad structure", "structure")]
    [InlineData("no type", "defaultLengthType")]
    [InlineData("zero width", "topWidthMm")]
    [InlineData("huge height", "heightMm")]
    [InlineData("huge offset", "effectiveOffsetMm")]
    [InlineData("long note", "note")]
    [InlineData("timing type", "defaultLengthType")]
    [InlineData("poly-v offset", "outerOffsetMm")]
    [InlineData("unknown pair", "equivalentProfileIds")]
    public async Task Bad_profiles_are_refused(string badCase, string field)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        using var response = await admin.PostAsJsonAsync("/api/belt-profiles", BadProfiles[badCase], Ct);

        await BranchTests.AssertValidationAsync(response, field);
    }

    [Fact]
    public async Task Timing_and_poly_v_profiles_need_no_length_type_nor_structure()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        using var timing = await admin.PostAsJsonAsync("/api/belt-profiles", new SaveBeltProfileRequest(CatalogTestData.NewProfileCode(), BeltKind.Timing), Ct);
        using var polyV = await admin.PostAsJsonAsync("/api/belt-profiles", new SaveBeltProfileRequest(CatalogTestData.NewProfileCode(), BeltKind.PolyV, HeightMm: 4.5m), Ct);

        Assert.Equal(HttpStatusCode.Created, timing.StatusCode);
        Assert.Equal(HttpStatusCode.Created, polyV.StatusCode);
    }

    [Fact]
    public async Task A_profile_changes_and_a_stale_edit_is_refused()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var code = CatalogTestData.NewProfileCode();
        var created = await admin.CreateBeltProfileAsync(Narrow(code));

        using var update = await admin.PutAsJsonAsync(
            $"/api/belt-profiles/{created.Id}",
            Narrow(code) with { Kind = BeltKind.Classic, DefaultLengthType = BeltLengthType.Li, IsActive = false, RowVersion = created.RowVersion }, Ct);
        var updated = await update.Content.ReadFromJsonAsync<BeltProfileSummary>(Ct);
        using var stale = await admin.PutAsJsonAsync(
            $"/api/belt-profiles/{created.Id}", Narrow(code) with { RowVersion = created.RowVersion }, Ct);

        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.Equal(BeltKind.Classic, updated!.Kind);
        Assert.Equal(BeltLengthType.Li, updated.DefaultLengthType);
        Assert.False(updated.IsActive);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
    }

    [Fact]
    public async Task Equivalent_profiles_are_kept_as_one_symmetric_pair()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var plain = await admin.CreateBeltProfileAsync(Narrow(CatalogTestData.NewProfileCode()));
        var cogged = await admin.CreateBeltProfileAsync(Narrow(CatalogTestData.NewProfileCode()) with
        {
            Structure = BeltStructure.Cogged,
            EquivalentProfileIds = [plain.Id, plain.Id],
        });

        var plainAfter = await admin.GetFromJsonAsync<BeltProfileSummary>($"/api/belt-profiles/{plain.Id}", Ct);
        using var self = await admin.PutAsJsonAsync(
            $"/api/belt-profiles/{plain.Id}", Narrow(plain.Code) with { EquivalentProfileIds = [plain.Id] }, Ct);
        using var cleared = await admin.PutAsJsonAsync(
            $"/api/belt-profiles/{plain.Id}", Narrow(plain.Code) with { EquivalentProfileIds = [] }, Ct);
        var coggedAfter = await admin.GetFromJsonAsync<BeltProfileSummary>($"/api/belt-profiles/{cogged.Id}", Ct);

        Assert.Equal([plain.Id], cogged.EquivalentProfileIds);
        Assert.Equal([cogged.Id], plainAfter!.EquivalentProfileIds);
        await BranchTests.AssertValidationAsync(self, "equivalentProfileIds");
        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
        Assert.Empty(coggedAfter!.EquivalentProfileIds);
    }

    [Fact]
    public async Task An_unused_profile_can_be_deleted_with_its_pairs()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var kept = await admin.CreateBeltProfileAsync(Narrow(CatalogTestData.NewProfileCode()));
        var deleted = await admin.CreateBeltProfileAsync(Narrow(CatalogTestData.NewProfileCode()) with { EquivalentProfileIds = [kept.Id] });

        using var delete = await admin.DeleteAsync($"/api/belt-profiles/{deleted.Id}", Ct);
        using var gone = await admin.GetAsync($"/api/belt-profiles/{deleted.Id}", Ct);
        var keptAfter = await admin.GetFromJsonAsync<BeltProfileSummary>($"/api/belt-profiles/{kept.Id}", Ct);

        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        Assert.Empty(keptAfter!.EquivalentProfileIds);
    }

    [Fact]
    public async Task The_standard_profiles_load_once_with_standard_widths_and_no_offsets()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        using var first = await admin.PostAsync("/api/belt-profiles/load-defaults", null, Ct);
        var added = await first.Content.ReadFromJsonAsync<LoadDefaultBeltProfilesResult>(Ct);
        using var second = await admin.PostAsync("/api/belt-profiles/load-defaults", null, Ct);
        var addedAgain = await second.Content.ReadFromJsonAsync<LoadDefaultBeltProfilesResult>(Ct);
        var profiles = (await ListAsync(admin)).ToDictionary(p => p.CanonicalCode);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(
            ["A", "B", "C", "Z", "SPZ", "SPA", "SPB", "SPC", "XPZ", "XPA", "XPB", "XPC", "AX", "BX", "CX",
             "3M", "5M", "8M", "14M", "T5", "T10", "AT5", "AT10", "GT2", "PJ", "PK", "PL"],
            added!.AddedCodes);
        Assert.Empty(addedAgain!.AddedCodes);

        Assert.Equal((BeltKind.Classic, BeltStructure.Plain, 17m, BeltLengthType.Li), Shape(profiles["B"]));
        Assert.Equal((BeltKind.Classic, BeltStructure.Cogged, 17m, BeltLengthType.Li), Shape(profiles["BX"]));
        Assert.Equal((BeltKind.Narrow, BeltStructure.Plain, 16.3m, BeltLengthType.Lw), Shape(profiles["SPB"]));
        Assert.Equal((BeltKind.Narrow, BeltStructure.Cogged, 22m, BeltLengthType.Lw), Shape(profiles["XPC"]));
        Assert.Equal(BeltKind.Timing, profiles["8M"].Kind);
        Assert.Null(profiles["8M"].DefaultLengthType);
        Assert.Equal(BeltKind.PolyV, profiles["PK"].Kind);
        Assert.All(profiles.Values.Where(p => added.AddedCodes.Contains(p.CanonicalCode)), p =>
        {
            Assert.Null(p.EffectiveOffsetMm);
            Assert.Null(p.OuterOffsetMm);
        });
        Assert.Equal([profiles["BX"].Id], profiles["B"].EquivalentProfileIds);
        Assert.Equal([profiles["SPB"].Id], profiles["XPB"].EquivalentProfileIds);
    }

    [Fact]
    public async Task Profiles_are_read_with_the_view_permission_and_changed_with_the_definitions_permission()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (_, viewer) = await factory.SignedInWithAsync(admin, "profil.gorur", CatalogPermissions.ProductsView);
        var (_, manager) = await factory.SignedInWithAsync(admin, "profil.yonetir", CatalogPermissions.DefinitionsManage);
        var (_, nobody) = await factory.SignedInWithAsync(admin, "profil.yok");
        using var viewerClient = viewer;
        using var managerClient = manager;
        using var nobodyClient = nobody;

        using var read = await viewer.GetAsync("/api/belt-profiles", Ct);
        using var viewerWrite = await viewer.PostAsJsonAsync("/api/belt-profiles", Narrow(CatalogTestData.NewProfileCode()), Ct);
        using var viewerDefaults = await viewer.PostAsync("/api/belt-profiles/load-defaults", null, Ct);
        using var managerWrite = await manager.PostAsJsonAsync("/api/belt-profiles", Narrow(CatalogTestData.NewProfileCode()), Ct);
        using var nobodyRead = await nobody.GetAsync("/api/belt-profiles", Ct);

        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, viewerWrite.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, viewerDefaults.StatusCode);
        Assert.Equal(HttpStatusCode.Created, managerWrite.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, nobodyRead.StatusCode);
    }

    private static (BeltKind, BeltStructure?, decimal?, BeltLengthType?) Shape(BeltProfileSummary p) =>
        (p.Kind, p.Structure, p.TopWidthMm, p.DefaultLengthType);

    private static async Task<List<BeltProfileSummary>> ListAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<List<BeltProfileSummary>>("/api/belt-profiles", Ct))!;
}

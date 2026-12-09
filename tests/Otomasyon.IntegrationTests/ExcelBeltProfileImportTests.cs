using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>The "Kayış profilleri" Excel template (issue 13, step 6): the screen's rules, equivalents by code, one version raise per file.</summary>
public sealed class ExcelBeltProfileImportTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const string Key = "kayis-profilleri";

    private static readonly string[] Headers =
        ["Kod", "Tür", "Yapı", "Üst genişlik", "Yükseklik", "Varsayılan uzunluk tipi", "Lw-Li farkı", "La-Li farkı", "Eş profiller", "Açıklama", "Aktif"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task New_profiles_may_name_each_other_and_the_file_raises_the_version_once()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (a, b, t) = (CatalogTestData.NewProfileCode(), CatalogTestData.NewProfileCode(), CatalogTestData.NewProfileCode());
        var file = ExcelTestData.Xlsx(Headers,
            [a, "Dar", "Düz", "16,3", "13", "Lw", "", "", b, "Excel", ""],
            [b, "Dar", "Dişli", "16.3", "13", "lw", "40", "60", a, "", "Evet"],
            [t, "Triger", "", "", "", "", "", "", "", "", "Hayır"]);
        var before = await DatabaseSnapshot.TakeAsync(factory);
        var version = await VersionAsync(admin);

        var dry = await admin.TryAsync(Key, file);
        Assert.Empty(DatabaseSnapshot.Changed(before, await DatabaseSnapshot.TakeAsync(factory)));
        Assert.True(dry.Invalid == 0, dry.Describe());
        Assert.Equal(3, dry.Created);

        var written = await admin.ImportAsync(Key, file);

        Assert.True(written.Committed, written.Describe());
        Assert.Equal(3, written.Created);
        Assert.Equal(version + 1, await VersionAsync(admin));
        var profiles = await ProfilesAsync(admin);
        var first = profiles[a];
        Assert.Equal((BeltKind.Narrow, BeltStructure.Plain, 16.3m, BeltLengthType.Lw), (first.Kind, first.Structure, first.TopWidthMm!.Value, first.DefaultLengthType!.Value));
        Assert.Null(first.EffectiveOffsetMm);
        Assert.Equal([profiles[b].Id], first.EquivalentProfileIds);
        Assert.Equal([first.Id], profiles[b].EquivalentProfileIds);
        Assert.Equal(40m, profiles[b].EffectiveOffsetMm);
        Assert.False(profiles[t].IsActive);
        Assert.Null(profiles[t].DefaultLengthType);

        var again = await admin.ImportAsync(Key, file, "&mode=update");
        Assert.Equal((0, 0, 3), (again.Created, again.Updated, again.Unchanged));
        Assert.Equal(version + 1, await VersionAsync(admin));
    }

    [Fact]
    public async Task A_used_profile_keeps_its_locked_fields_but_a_missing_offset_may_be_filled()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await admin.CreateCategoryAsync(scheme: CodeScheme.Belt);
        var code = CatalogTestData.NewProfileCode();
        var profile = await admin.CreateBeltProfileAsync(new(code, BeltKind.Narrow, BeltStructure.Plain, 20, 16, BeltLengthType.Lw, 60, null));
        await admin.PostAsync<BaseCodeSummary>("/api/base-codes", new SaveBaseCodeRequest($"{profile.Code} 2000", category.Id));

        var kind = await admin.TryAsync(Key, ExcelTestData.Xlsx(Headers, [code, "Klasik", "", "", "", "", "", "", "", "", ""]), "&mode=update");
        var offset = await admin.TryAsync(Key, ExcelTestData.Xlsx(Headers, [code, "", "", "", "", "", "61", "", "", "", ""]), "&mode=update");
        var filled = await admin.ImportAsync(Key, ExcelTestData.Xlsx(Headers, [code, "", "", "21", "", "", "", "100", "", "Not", ""]), "&mode=update");

        Assert.Contains(kind.Issues, i => i.Column == "Tür" && i.Message.Contains("Ana kodda kullanılan profilin türü değiştirilemez", StringComparison.Ordinal));
        Assert.Contains(offset.Issues, i => i.Column == "Lw-Li farkı" && i.Message.Contains("Lw−Li farkı değiştirilemez", StringComparison.Ordinal));
        Assert.True(filled.Committed, filled.Describe());
        Assert.Equal(1, filled.Updated);
        var after = (await ProfilesAsync(admin))[code];
        Assert.Equal((21m, 60m, 100m, "Not", BeltKind.Narrow), (after.TopWidthMm!.Value, after.EffectiveOffsetMm!.Value, after.OuterOffsetMm!.Value, after.Note!, after.Kind));
    }

    [Fact]
    public async Task Bad_rows_are_reported_and_add_only_mode_leaves_a_known_profile_alone()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var known = await admin.CreateBeltProfileAsync(new(CatalogTestData.NewProfileCode(), BeltKind.Classic, BeltStructure.Plain, 17, 11, BeltLengthType.Li));
        var version = await VersionAsync(admin);
        var file = ExcelTestData.Xlsx(Headers,
            [known.Code, "Dar", "", "", "", "", "", "", "", "", ""],
            [CatalogTestData.NewProfileCode(), "Dar", "Düz", "", "", "Lw", "", "", "YOKBOYLE", "", ""],
            [CatalogTestData.NewProfileCode(), "", "", "", "", "", "", "", "", "", ""],
            [CatalogTestData.NewProfileCode(), "Triger", "", "", "", "Lw", "", "", "", "", ""],
            ["LI", "Dar", "Düz", "", "", "Lw", "", "", "", "", ""]);

        var report = await admin.ImportAsync(Key, file);

        Assert.False(report.Committed);
        Assert.Equal(4, report.Invalid);
        Assert.Equal(1, report.Unchanged);
        Assert.Contains(report.Issues, i => i.Row == 3 && i.Column == "Eş profiller" && i.Message.Contains("YOKBOYLE", StringComparison.Ordinal));
        Assert.Contains(report.Issues, i => i.Row == 4 && i.Column == "Tür");
        Assert.Contains(report.Issues, i => i.Row == 5 && i.Column == "Varsayılan uzunluk tipi");
        Assert.Contains(report.Issues, i => i.Row == 6 && i.Column == "Kod");
        Assert.Equal(version, await VersionAsync(admin));
        Assert.Equal(BeltKind.Classic, (await ProfilesAsync(admin))[known.CanonicalCode].Kind);
    }

    [Fact]
    public async Task Rows_must_agree_about_a_pair_and_an_empty_cell_follows_the_filled_row()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var x = await admin.CreateBeltProfileAsync(new(CatalogTestData.NewProfileCode(), BeltKind.Timing));
        var y = await admin.CreateBeltProfileAsync(new(CatalogTestData.NewProfileCode(), BeltKind.Timing, EquivalentProfileIds: [x.Id]));
        var z = await admin.CreateBeltProfileAsync(new(CatalogTestData.NewProfileCode(), BeltKind.Timing));

        var clash = await admin.TryAsync(Key, ExcelTestData.Xlsx(Headers,
            [x.Code, "", "", "", "", "", "", "", z.Code, "", ""],
            [z.Code, "", "", "", "", "", "", "", y.Code, "", ""]), "&mode=update");
        Assert.Equal(2, clash.Invalid);
        Assert.All(clash.Issues, i => Assert.Equal("Eş profiller", i.Column));

        // Y's row comes first and leaves the cell empty; X's row drops Y and takes Z, so Y loses X whatever the order.
        var moved = await admin.ImportAsync(Key, ExcelTestData.Xlsx(Headers,
            [y.Code, "", "", "", "", "", "", "", "", "Boş", ""],
            [x.Code, "", "", "", "", "", "", "", z.Code, "", ""]), "&mode=update");

        Assert.True(moved.Committed, moved.Describe());
        var profiles = await ProfilesAsync(admin);
        Assert.Equal([z.Id], profiles[x.CanonicalCode].EquivalentProfileIds);
        Assert.Empty(profiles[y.CanonicalCode].EquivalentProfileIds);
        Assert.Equal([x.Id], profiles[z.CanonicalCode].EquivalentProfileIds);
    }

    private static async Task<long> VersionAsync(HttpClient admin) =>
        (await admin.GetFromJsonAsync<EquivalenceStatus>("/api/equivalence/status", Ct))!.Version;

    private static async Task<Dictionary<string, BeltProfileSummary>> ProfilesAsync(HttpClient admin) =>
        (await admin.GetFromJsonAsync<List<BeltProfileSummary>>("/api/belt-profiles", Ct))!.ToDictionary(p => p.CanonicalCode);
}

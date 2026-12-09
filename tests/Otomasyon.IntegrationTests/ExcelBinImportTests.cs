using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using static Otomasyon.IntegrationTests.InventoryTestData;

namespace Otomasyon.IntegrationTests;

/// <summary>The "Raflar" Excel template (issue 13, step 4): shelves opened from a file through the bin writer.</summary>
public sealed class ExcelBinImportTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static readonly string[] Headers = ["Lokasyon kodu", "Raf kodu", "Not"];

    [Fact]
    public async Task A_mixed_file_is_reported_row_by_row_and_the_dry_run_writes_nothing()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "XR-1");
        await CreateBinAsync(admin, branch.Id, "AA01");
        var file = ExcelTestData.Xlsx(Headers, ["XR-1", "ZZ01", ""], ["xr-1", "zz02", "üst"], ["XR-1", "zz 03", ""], ["XR-1", "AA01", ""], ["XR-1", "GELENLER", ""]);
        var before = await DatabaseSnapshot.TakeAsync(factory);

        var report = await admin.TryAsync("raflar", file);

        Assert.Empty(DatabaseSnapshot.Changed(before, await DatabaseSnapshot.TakeAsync(factory)));
        Assert.Equal((5, 2, 1, 2), (report.Rows, report.Created, report.Unchanged, report.Invalid));
        Assert.Equal([4, 6], report.Issues.Select(i => i.Row));
        Assert.All(report.Issues, i => Assert.Equal("Raf kodu", i.Column));
        Assert.Equal(BinCodeRules.FormatMessage, report.Issues[0].Message);
        Assert.Equal(["AA01"], await ShelfCodesAsync(admin, branch.Id));
    }

    [Fact]
    public async Task A_file_with_an_invalid_row_opens_nothing_and_a_clean_one_opens_all()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "XR-2");
        await CreateBinAsync(admin, branch.Id, "AA01");

        var dirty = ExcelTestData.Xlsx(Headers, ["XR-2", "ZZ01", ""], ["XR-2", "zz 03", ""]);
        var dry = await admin.TryAsync("raflar", dirty);
        using (var refused = await admin.PostAsync($"/api/excel/imports/raflar?commit=true&expectedHash={dry.FileHash}", ExcelTestData.Upload(dirty), TestContext.Current.CancellationToken))
        {
            Assert.Equal(System.Net.HttpStatusCode.OK, refused.StatusCode);
        }

        Assert.Equal(["AA01"], await ShelfCodesAsync(admin, branch.Id));

        var clean = ExcelTestData.Xlsx(Headers, ["XR-2", "ZZ01", "ön"], ["XR-2", "ZZ02", ""], ["XR-2", "ZZ03", ""], ["XR-2", "AA01", ""]);
        var written = await admin.ImportAsync("raflar", clean);
        var again = await admin.ImportAsync("raflar", clean);

        Assert.True(written.Committed);
        Assert.Equal((3, 1, 3), (written.Created, written.Unchanged, written.Written));
        Assert.Equal(["AA01", "ZZ01", "ZZ02", "ZZ03"], await ShelfCodesAsync(admin, branch.Id));
        Assert.Equal("ön", (await ListAsync(admin, branch.Id)).Single(b => b.Code == "ZZ01").Note);
        Assert.Equal((0, 4), (again.Created, again.Unchanged));
    }

    [Fact]
    public async Task A_shelf_written_twice_in_the_file_and_an_unknown_location_are_invalid_rows()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await CreateBranchAsync(admin, "XR-3");

        var report = await admin.TryAsync("raflar", ExcelTestData.Xlsx(Headers, ["XR-3", "B1", ""], ["XR-3", "b1", ""], ["YOK-9", "B1", ""]));

        Assert.Equal(2, report.Invalid);
        Assert.Equal("2. satırla aynı kayıt; her kayıt dosyada bir kez olmalı.", report.Issues.Single(i => i.Row == 3).Message);
        var unknown = report.Issues.Single(i => i.Row == 4);
        Assert.Equal("Lokasyon kodu", unknown.Column);
        Assert.StartsWith("Lokasyon bulunamadı: 'YOK-9'", unknown.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_location_the_user_cannot_operate_is_an_invalid_row()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var open = await CreateBranchAsync(admin, "XR-4");
        var closed = await CreateBranchAsync(admin, "XR-5");
        var (_, user) = await UserAsync(
            factory, admin, "raf-ice", [InventoryPermissions.BinsImport],
            new UserBranchAccessEntry(open.Id, BranchAccessLevel.Operate), new UserBranchAccessEntry(closed.Id, BranchAccessLevel.View));

        var report = await user.TryAsync("raflar", ExcelTestData.Xlsx(Headers, ["XR-4", "C1", ""], ["XR-5", "C1", ""]));

        Assert.Equal((1, 1), (report.Created, report.Invalid));
        Assert.Equal(3, report.Issues.Single().Row);
        Assert.Equal("Bu lokasyonda raf açma ve değiştirme yetkiniz yok.", report.Issues.Single().Message);
    }

    [Fact]
    public async Task Fifteen_hundred_shelves_are_written_in_two_parts()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "XR-6");
        var rows = Enumerable.Range(1, 1500).Select(i => new[] { "XR-6", $"P{i:D4}", "" }).ToArray();

        var report = await admin.ImportAsync("raflar", ExcelTestData.Xlsx(Headers, rows));

        Assert.Equal(1500, report.Created);
        Assert.Equal(1500, (await ShelfCodesAsync(admin, branch.Id)).Count);
    }
}

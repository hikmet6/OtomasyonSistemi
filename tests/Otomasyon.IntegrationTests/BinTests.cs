using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Inventory.Contracts;
using static Otomasyon.IntegrationTests.InventoryTestData;

namespace Otomasyon.IntegrationTests;

/// <summary>Opening, reading and changing shelf bins (issue 09).</summary>
public sealed class BinTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_bin_is_opened_with_its_code_in_capitals()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "TEK-1");

        var bin = await CreateBinAsync(admin, branch.Id, " ab01 ", "  kapı yanı ");
        var read = await admin.GetFromJsonAsync<BinInfo>($"/api/bins/{bin.Id}", Ct);

        Assert.Equal("AB01", bin.Code);
        Assert.Equal("kapı yanı", bin.Note);
        Assert.Equal(BinKind.Shelf, bin.Kind);
        Assert.Equal(branch.Id, bin.BranchId);
        Assert.Equal("TEK-1", bin.BranchCode);
        Assert.True(bin.IsActive);
        Assert.True(bin.Enabled);
        Assert.Equivalent(bin, read, strict: true);
    }

    [Fact]
    public async Task The_same_code_cannot_be_opened_twice_at_a_location_but_can_at_another()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var store = await CreateBranchAsync(admin, "IKI-M");
        var warehouse = await CreateBranchAsync(admin, "IKI-D");
        await CreateBinAsync(admin, store.Id, "AB01");

        using var again = await PostBinAsync(admin, store.Id, "ab01");
        using var elsewhere = await PostBinAsync(admin, warehouse.Id, "AB01");

        await BranchTests.AssertValidationAsync(again, "code");
        Assert.Contains("Bu lokasyonda bu kodlu bir raf zaten var.", await again.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Created, elsewhere.StatusCode);
    }

    [Theory]
    [InlineData("ÇAY1")]
    [InlineData("AA 07")]
    [InlineData("AA:07")]
    [InlineData("AA_07")]
    [InlineData("123456789012345678901")]
    [InlineData("")]
    [InlineData("GELENLER")]
    [InlineData("yoldaki")]
    public async Task A_code_against_the_rules_is_refused(string code)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, $"KURAL-{Math.Abs(code.GetHashCode()) % 100000}");

        using var response = await PostBinAsync(admin, branch.Id, code);

        await BranchTests.AssertValidationAsync(response, "code");
        Assert.Empty(await ShelfCodesAsync(admin, branch.Id));
    }

    [Fact]
    public async Task A_note_is_at_most_a_hundred_characters()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "NOT-1");

        using var response = await PostBinAsync(admin, branch.Id, "N1", new string('x', 101));

        await BranchTests.AssertValidationAsync(response, "note");
    }

    [Fact]
    public async Task Eight_simultaneous_openings_of_one_code_give_one_bin_and_seven_validation_errors()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "YARIS-R");

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => PostBinAsync(admin, branch.Id, "YR01")));
        var statuses = responses.Select(r => r.StatusCode).ToList();
        foreach (var response in responses)
        {
            response.Dispose();
        }

        Assert.Equal(1, statuses.Count(s => s == HttpStatusCode.Created));
        Assert.Equal(7, statuses.Count(s => s == HttpStatusCode.BadRequest));
        Assert.Equal(["YR01"], await ShelfCodesAsync(admin, branch.Id));
    }

    [Fact]
    public async Task A_bin_at_an_unknown_location_and_an_unknown_bin_are_not_found()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        using var create = await PostBinAsync(admin, Guid.NewGuid(), "X1");
        using var list = await admin.GetAsync($"/api/branches/{Guid.NewGuid()}/bins", Ct);
        using var get = await admin.GetAsync($"/api/bins/{Guid.NewGuid()}", Ct);
        using var put = await PutBinAsync(admin, Guid.NewGuid(), "X1", null, true);
        using var delete = await admin.DeleteAsync($"/api/bins/{Guid.NewGuid()}", Ct);

        Assert.Equal(HttpStatusCode.NotFound, create.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, list.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, put.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, delete.StatusCode);
    }

    [Fact]
    public async Task The_code_and_note_of_a_bin_can_change_but_not_to_a_code_the_location_already_has()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "DEGIS-R");
        var first = await CreateBinAsync(admin, branch.Id, "AA1");
        await CreateBinAsync(admin, branch.Id, "AA02");

        using var rename = await PutBinAsync(admin, first.Id, "aa01", "alt sıra", true);
        var renamed = await rename.Content.ReadFromJsonAsync<BinInfo>(Ct);
        using var clash = await PutBinAsync(admin, first.Id, "AA02", null, true);
        using var invalid = await PutBinAsync(admin, first.Id, "AA 01", null, true);

        Assert.Equal(HttpStatusCode.OK, rename.StatusCode);
        Assert.Equal("AA01", renamed!.Code);
        Assert.Equal("alt sıra", renamed.Note);
        await BranchTests.AssertValidationAsync(clash, "code");
        await BranchTests.AssertValidationAsync(invalid, "code");
        Assert.Equal(["AA01", "AA02"], await ShelfCodesAsync(admin, branch.Id));
    }

    [Fact]
    public async Task An_empty_bin_without_history_is_deleted()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "SIL-R");
        var bin = await CreateBinAsync(admin, branch.Id, "S1");

        using var delete = await admin.DeleteAsync($"/api/bins/{bin.Id}", Ct);
        using var get = await admin.GetAsync($"/api/bins/{bin.Id}", Ct);

        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
        Assert.Empty(await ShelfCodesAsync(admin, branch.Id));
    }
}

using Otomasyon.Modules.Inventory.Contracts;
using static Otomasyon.IntegrationTests.InventoryTestData;

namespace Otomasyon.IntegrationTests;

/// <summary>Bins come back in natural code order (AA2 before AA10), filtered by code, kind and state.</summary>
public sealed class BinOrderTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    [Fact]
    public async Task Shelves_come_in_natural_code_order()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "SIRA-1");
        foreach (var code in new[] { "AA10", "AA2", "PALET-10", "AA1", "AB01", "B5", "PALET-2", "AB1", "10", "2" })
        {
            await CreateBinAsync(admin, branch.Id, code);
        }

        var codes = await ShelfCodesAsync(admin, branch.Id);

        Assert.Equal(["2", "10", "AA1", "AA2", "AA10", "AB01", "AB1", "B5", "PALET-2", "PALET-10"], codes);
    }

    [Fact]
    public async Task Hyphens_and_dots_sort_in_the_database_exactly_as_in_memory()
    {
        // Under a case-insensitive Windows collation the hyphen is ignored at the first level, so A-2 would land among
        // A1 and A10; the SortKey column is binary (BIN2) so SQL agrees with NaturalCode.Compare.
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "SIRA-NOKTA");
        string[] created = ["A10", "A-2", "A1", "A.1", "A2", "A-10", "A.10", "A-1"];
        foreach (var code in created)
        {
            await CreateBinAsync(admin, branch.Id, code);
        }

        var codes = await ShelfCodesAsync(admin, branch.Id);

        Assert.Equal(created.Order(SharedKernel.NaturalCode.Comparer), codes);
        Assert.Equal(["A-1", "A-2", "A-10", "A.1", "A.10", "A1", "A2", "A10"], codes);
    }

    [Fact]
    public async Task The_query_finds_codes_containing_it_in_any_case()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "SIRA-2");
        foreach (var code in new[] { "AA1", "AB1", "BA2", "CC3" })
        {
            await CreateBinAsync(admin, branch.Id, code);
        }

        Assert.Equal(["AA1", "AB1", "BA2"], await ShelfCodesAsync(admin, branch.Id, "?q=a&kind=Shelf"));
        Assert.Equal(["CC3"], await ShelfCodesAsync(admin, branch.Id, "?q=c"));
        Assert.Equal(["AB1"], await ShelfCodesAsync(admin, branch.Id, "?q=b1"));
    }

    [Fact]
    public async Task The_state_filter_shows_active_or_inactive_bins()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "SIRA-3");
        await CreateBinAsync(admin, branch.Id, "A1");
        var passive = await CreateBinAsync(admin, branch.Id, "A2");
        using var deactivate = await PutBinAsync(admin, passive.Id, "A2", null, false);

        Assert.Equal(["A1", "A2"], await ShelfCodesAsync(admin, branch.Id));
        Assert.Equal(["A1"], await ShelfCodesAsync(admin, branch.Id, "?isActive=true"));
        Assert.Equal(["A2"], await ShelfCodesAsync(admin, branch.Id, "?isActive=false"));
        Assert.False((await ListAsync(admin, branch.Id, "?kind=Shelf&isActive=false")).Single().IsActive);
    }
}

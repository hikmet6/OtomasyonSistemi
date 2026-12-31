using System.Net;
using System.Net.Http.Json;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Parties.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>Lists the server cuts, each with one row more than it returns: a search asks the server, so the row that is not listed is found.</summary>
public sealed class ListCapTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The Cariler list searches with its own cap; the boxes of the forms keep their few suggestions.</summary>
    [Fact]
    public async Task A_search_of_the_party_list_does_not_stop_at_the_suggestions_of_the_boxes()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await InsertAsync(PartyLists.Parties + 1,
            "parties.Parties (Id, CompanyId, Code, Title, TitleSearchKey, Kind, IsCustomer, IsSupplier, IsActive, CreatedAt)",
            "NEWID(), (SELECT TOP 1 Id FROM org.Companies), 'K-' + n, 'Kapak ' + n, 'KAPAK ' + n, 1, 1, 0, 1, SYSDATETIMEOFFSET()");
        var last = $"Kapak {PartyLists.Parties + 1:D6}";

        var boxes = await ReadAsync<PartyListItem>(admin, "/api/parties?q=kapak");
        var searched = await ReadAsync<PartyListItem>(admin, "/api/parties?q=kapak&list=true");
        var whole = await ReadAsync<PartyListItem>(admin, "/api/parties?list=true");
        var one = await ReadAsync<PartyListItem>(admin, $"/api/parties?q={Uri.EscapeDataString(last)}&list=true");
        using var tooShort = await admin.GetAsync("/api/parties?q=ka&list=true", Ct);

        Assert.Equal((20, PartyLists.Parties, PartyLists.Parties), (boxes.Count, searched.Count, whole.Count));
        Assert.DoesNotContain(searched, p => p.Title == last);
        Assert.Equal(last, Assert.Single(one).Title);
        await BranchTests.AssertValidationAsync(tooShort, "q");
    }

    /// <summary>The boxes offer active parties: passive ones that sort before are left out before the suggestions are counted.</summary>
    [Fact]
    public async Task Passive_parties_do_not_fill_the_suggestions_of_a_box()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await InsertAsync(20,
            "parties.Parties (Id, CompanyId, Code, Title, TitleSearchKey, Kind, IsCustomer, IsSupplier, IsActive, CreatedAt)",
            "NEWID(), (SELECT TOP 1 Id FROM org.Companies), 'P-' + n, 'Pasifli ' + n, 'PASIFLI ' + n, 1, 1, 0, 0, SYSDATETIMEOFFSET()");
        await admin.PostAsync<PartySummary>("/api/parties", new SavePartyRequest("Pasifli Z", PartyKind.Company, IsCustomer: true, IsSupplier: false));

        var active = await ReadAsync<PartyListItem>(admin, "/api/parties?q=pasifli&role=customer&active=true");
        var all = await ReadAsync<PartyListItem>(admin, "/api/parties?q=pasifli&role=customer");

        Assert.Equal("Pasifli Z", Assert.Single(active).Title);
        Assert.Equal((20, false), (all.Count, all.Any(p => p.IsActive)));
    }

    [Fact]
    public async Task A_base_code_past_the_end_of_the_list_is_found_by_a_search()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await admin.CreateCategoryAsync();
        await InsertAsync(CatalogLists.BaseCodes + 1,
            "catalog.BaseCodes (Id, CompanyId, CategoryId, Code, CanonicalCode, CreatedAt)",
            $"NEWID(), (SELECT TOP 1 Id FROM org.Companies), '{category.Id}', 'KPK' + n, 'KPK' + n, SYSDATETIMEOFFSET()");
        var last = $"KPK{CatalogLists.BaseCodes + 1:D6}";

        var list = await ReadAsync<BaseCodeSummary>(admin, $"/api/base-codes?categoryId={category.Id}");
        var found = await ReadAsync<BaseCodeSummary>(admin, $"/api/base-codes?categoryId={category.Id}&q={last}");

        Assert.Equal((CatalogLists.BaseCodes, false), (list.Count, list.Any(b => b.Code == last)));
        Assert.Equal(last, Assert.Single(found).Code);
    }

    [Fact]
    public async Task A_group_past_the_end_of_the_list_is_found_by_a_search()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await InsertAsync(CatalogLists.Equivalence + 1,
            "catalog.EquivalenceGroups (Id, CompanyId, Name, NameSearchKey, CreatedAt)",
            "NEWID(), (SELECT TOP 1 Id FROM org.Companies), 'Kapak ' + n, 'KAPAK ' + n, SYSDATETIMEOFFSET()");
        var last = $"Kapak {CatalogLists.Equivalence + 1:D6}";

        var list = await ReadAsync<EquivalenceGroupSummary>(admin, "/api/equivalence/groups");
        var found = await ReadAsync<EquivalenceGroupSummary>(admin, $"/api/equivalence/groups?q={Uri.EscapeDataString(last.ToLowerInvariant())}");

        Assert.Equal((CatalogLists.Equivalence, false), (list.Count, list.Any(g => g.Name == last)));
        Assert.Equal(last, Assert.Single(found).Name);
    }

    /// <summary>Ana Kod Eşleri searches both its lists: a pair by either code, a rule by either pattern.</summary>
    [Fact]
    public async Task A_pair_and_a_rule_past_the_end_of_their_lists_are_found_by_a_search()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await admin.CreateCategoryAsync();
        await InsertAsync(CatalogLists.Equivalence + 1,
            "catalog.BaseCodeAliases (Id, CompanyId, CategoryId, FromCode, ToCode, Kind, CreatedAt)",
            $"NEWID(), (SELECT TOP 1 Id FROM org.Companies), '{category.Id}', 'KA' + n, 'KB' + n, {(int)BaseCodeAliasKind.Full}, SYSDATETIMEOFFSET()");
        await InsertAsync(CatalogLists.Equivalence + 1,
            "catalog.BaseCodeRules (Id, CompanyId, CategoryId, FromPattern, ToPattern, CreatedAt)",
            $"NEWID(), (SELECT TOP 1 Id FROM org.Companies), '{category.Id}', 'KC' + n + '##', 'KD' + n + '##', SYSDATETIMEOFFSET()");
        var last = $"{CatalogLists.Equivalence + 1:D6}";

        var pairs = await ReadAsync<BaseCodeAliasSummary>(admin, $"/api/equivalence/base-aliases?categoryId={category.Id}");
        var pair = await ReadAsync<BaseCodeAliasSummary>(admin, $"/api/equivalence/base-aliases?q=kb{last}");
        var rules = await ReadAsync<BaseCodeRuleSummary>(admin, $"/api/equivalence/base-rules?categoryId={category.Id}");
        var byFrom = await ReadAsync<BaseCodeRuleSummary>(admin, $"/api/equivalence/base-rules?q=kc{last}");
        var byTo = await ReadAsync<BaseCodeRuleSummary>(admin, $"/api/equivalence/base-rules?categoryId={category.Id}&q=KD{last}%23%23");

        Assert.Equal((CatalogLists.Equivalence, CatalogLists.Equivalence), (pairs.Count, rules.Count));
        Assert.Equal("KA" + last, Assert.Single(pair).FromCode);
        Assert.Equal($"KC{last}##", Assert.Single(byFrom).FromPattern);
        Assert.Equal($"KC{last}##", Assert.Single(byTo).FromPattern);
    }

    /// <summary>Raflar: the server searches by code, state and first letters. The letters are those before the first one that is none: A finds A01 and not AB01.</summary>
    [Fact]
    public async Task A_shelf_past_the_end_of_the_list_is_found_by_its_code_and_by_its_letters()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await admin.CreateBranchAsync();
        var areas = await ReadAsync<BinInfo>(admin, $"/api/branches/{branch.Id}/bins");
        await InsertAsync(BinLists.Bins + 1,
            "inventory.Bins (Id, CompanyId, BranchId, Kind, Code, SortKey, IsActive, CreatedAt)",
            $"NEWID(), (SELECT TOP 1 Id FROM org.Companies), '{branch.Id}', {(int)BinKind.Shelf}, 'A' + n, 'A' + n, 1, SYSDATETIMEOFFSET()");
        await InsertAsync(1,
            "inventory.Bins (Id, CompanyId, BranchId, Kind, Code, SortKey, IsActive, CreatedAt)",
            $"NEWID(), (SELECT TOP 1 Id FROM org.Companies), '{branch.Id}', {(int)BinKind.Shelf}, 'AB' + n, 'AB' + n, 0, SYSDATETIMEOFFSET()");
        var last = $"A{BinLists.Bins + 1:D6}";

        var list = await ReadAsync<BinInfo>(admin, $"/api/branches/{branch.Id}/bins");
        var byCode = await ReadAsync<BinInfo>(admin, $"/api/branches/{branch.Id}/bins?kind=Shelf&q={last.ToLowerInvariant()}");
        var byLetters = await ReadAsync<BinInfo>(admin, $"/api/branches/{branch.Id}/bins?kind=Shelf&prefix=ab");
        var byOne = await ReadAsync<BinInfo>(admin, $"/api/branches/{branch.Id}/bins?kind=Shelf&prefix=A&q=001");
        var active = await ReadAsync<BinInfo>(admin, $"/api/branches/{branch.Id}/bins?kind=Shelf&prefix=AB&isActive=true");
        using var pattern = await admin.GetAsync($"/api/branches/{branch.Id}/bins?prefix=%25", Ct);

        // The areas come first, so a cut list never lacks one.
        Assert.Equal((BinLists.Bins, areas.Count, false), (list.Count, list.Count(b => b.Kind != BinKind.Shelf), list.Any(b => b.Code == last)));
        Assert.Equal(last, Assert.Single(byCode).Code);
        Assert.Equal("AB000001", Assert.Single(byLetters).Code);
        Assert.DoesNotContain(byOne, b => b.Code == "AB000001");
        Assert.Contains(byOne, b => b.Code == "A000001");
        Assert.Empty(active);
        await BranchTests.AssertValidationAsync(pattern, "prefix");
    }

    private static async Task<List<T>> ReadAsync<T>(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<List<T>>(Ct))!;
    }

    /// <summary>Writes rows straight into a table; <c>n</c> in the values is the row's number in six digits, from 000001.</summary>
    private async Task InsertAsync(int rows, string table, string values)
    {
        await using var connection = new SqlConnection(factory.Services.GetRequiredService<IConfiguration>().GetConnectionString("Otomasyon"));
        await connection.OpenAsync(Ct);
        await using var insert = connection.CreateCommand();
#pragma warning disable CA2100 // The text is the test's own.
        insert.CommandText =
            $"INSERT INTO {table} SELECT {values} FROM (SELECT TOP {rows} RIGHT('000000' + CAST(ROW_NUMBER() OVER (ORDER BY a.object_id) AS varchar(10)), 6) AS n " +
            "FROM sys.all_objects a CROSS JOIN sys.all_objects b) t";
#pragma warning restore CA2100
        Assert.Equal(rows, await insert.ExecuteNonQueryAsync(Ct));
    }
}

using System.Net;
using System.Net.Http.Json;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using static Otomasyon.IntegrationTests.QuoteTestData;

namespace Otomasyon.IntegrationTests;

/// <summary>The discounts of a customer through the API, and what of them reaches a quote (CRM-11).</summary>
public sealed class DiscountTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Discounts(Guid party) => $"/api/crm/parties/{party}/discounts";

    [Fact]
    public async Task The_discounts_are_saved_and_replaced_as_a_whole()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (party, setup, other) = (await admin.CreateCustomerAsync(), await admin.CreateSetupAsync(), await admin.CreateBrandAsync());
        var empty = await ReadAsync(admin, party);
        Assert.Equal((null, 0, null), (empty.GeneralPercent, empty.Exceptions.Count, empty.ChangedAt));

        var first = await SavedAsync(admin, party, new(12.5m, [new(null, setup.Category.Id, 7), new(setup.Brand.Id, null, 0)], empty.RowVersion));
        Assert.Equal(first, await ReadAsync(admin, party));
        Assert.Equal(12.5m, first.GeneralPercent);
        Assert.Equal(
            [new(setup.Brand.Id, null, setup.Brand.Name, 0), new CustomerDiscountException(null, setup.Category.Id, setup.Category.Name, 7)], first.Exceptions);
        Assert.NotNull(first.ChangedAt);
        Assert.NotNull(first.ChangedByName);

        // One changed, one gone, one new; the general percent is taken out.
        var second = await SavedAsync(admin, party, new(null, [new(setup.Brand.Id, null, 3), new(other.Id, null, 4)], first.RowVersion));
        Assert.Null(second.GeneralPercent);
        Assert.Equal([(setup.Brand.Id, 3m), (other.Id, 4m)], second.Exceptions.Select(e => (e.BrandId!.Value, e.Percent)).OrderBy(e => e.Item2));

        // The version moves even when only an exception changed.
        var third = await SavedAsync(admin, party, new(null, [new(setup.Brand.Id, null, 9), new(other.Id, null, 4)], second.RowVersion));
        using var late = await admin.PutAsJsonAsync(Discounts(party), new SaveCustomerDiscountsRequest(1, RowVersion: second.RowVersion), Ct);
        Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
        Assert.Equal(third, await ReadAsync(admin, party));
    }

    [Fact]
    public async Task Of_first_saves_at_once_one_is_written_whole()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (party, brand) = (await admin.CreateCustomerAsync(), (await admin.CreateBrandAsync()).Id);
        var opened = (await ReadAsync(admin, party)).RowVersion;

        var answers = await Task.WhenAll(Enumerable.Range(1, 6).Select(i => admin.PutAsJsonAsync(
            Discounts(party), new SaveCustomerDiscountsRequest(i, [new(brand, null, i)], opened), Ct)));

        Assert.Single(answers, a => a.StatusCode == HttpStatusCode.OK);
        Assert.Equal(5, answers.Count(a => a.StatusCode == HttpStatusCode.Conflict));
        var stands = await ReadAsync(admin, party);
        Assert.Equal(stands.GeneralPercent, Assert.Single(stands.Exceptions).Percent);
    }

    /// <summary>The rules are there already, and everybody adds the same brand to them.</summary>
    [Fact]
    public async Task Of_edits_at_once_that_add_the_same_brand_one_is_written_whole()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (party, kept, added) = (await admin.CreateCustomerAsync(), (await admin.CreateBrandAsync()).Id, (await admin.CreateBrandAsync()).Id);
        var opened = (await SavedAsync(admin, party, new(50, [new(kept, null, 50)]))).RowVersion;

        var answers = await Task.WhenAll(Enumerable.Range(1, 6).Select(i => admin.PutAsJsonAsync(
            Discounts(party), new SaveCustomerDiscountsRequest(i, [new(kept, null, i), new(added, null, i)], opened), Ct)));

        Assert.Single(answers, a => a.StatusCode == HttpStatusCode.OK);
        Assert.Equal(5, answers.Count(a => a.StatusCode == HttpStatusCode.Conflict));
        var stands = await ReadAsync(admin, party);
        Assert.Equal([stands.GeneralPercent!.Value, stands.GeneralPercent.Value], stands.Exceptions.Select(e => e.Percent));
    }

    [Fact]
    public async Task Wrong_rules_are_refused_at_their_box()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (party, setup) = (await admin.CreateCustomerAsync(), await admin.CreateSetupAsync());

        foreach (var (request, field) in new (SaveCustomerDiscountsRequest, string)[]
        {
            (new(101), "generalPercent"), (new(1, [new(setup.Brand.Id, null, 1), new(Guid.NewGuid(), null, 1)]), "exceptions[1].brandId"),
            (new(1, [new(null, Guid.NewGuid(), 1)]), "exceptions[0].categoryId"), (new(1, [new(setup.Brand.Id, setup.Category.Id, 1)]), "exceptions[0].brandId"),
        })
        {
            using var refused = await admin.PutAsJsonAsync(Discounts(party), request, Ct);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.True((await StockOperationTestData.ProblemAsync(refused)).GetProperty("errors").TryGetProperty(field, out _), field);
        }

        var supplier = (await admin.CreatePartyAsync(isSupplier: true)).Id;
        using var ofSupplier = await admin.PutAsJsonAsync(Discounts(supplier), new SaveCustomerDiscountsRequest(5), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, ofSupplier.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync(Discounts(Guid.NewGuid()), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsJsonAsync(Discounts(Guid.NewGuid()), new SaveCustomerDiscountsRequest(5), Ct)).StatusCode);

        // The database keeps them too.
        foreach (var values in new[] { "NULL, NULL, 1", "NEWID(), NEWID(), 1", "NEWID(), NULL, 101" })
        {
            await Assert.ThrowsAsync<SqlException>(() => ReportingModuleTests.ScalarAsync(
                factory, $"INSERT crm.CustomerDiscountExceptions (Id, PartyId, BrandId, CategoryId, [Percent]) VALUES (NEWID(), '{party}', {values}); SELECT 1"));
        }
    }

    [Fact]
    public async Task A_writer_learns_the_percents_of_the_cards_and_not_the_rules()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var child = await admin.CreateCategoryAsync(parentId: setup.Category.Id);
        var (brand, free) = (await admin.CreateBrandAsync(), await admin.CreateSetupAsync());
        var ofBrand = await admin.CreateProductAsync(setup.ProductRequest("6204"));
        var ofChild = await admin.CreateProductAsync(setup.ProductRequest("6205") with { CategoryId = child.Id, BrandId = brand.Id });
        var general = await admin.CreateProductAsync(free.ProductRequest("6206"));
        var candidate = await admin.PostAsync<PartySummary>("/api/parties", new SavePartyRequest(CatalogTestData.NewName("Aday"), PartyKind.Company, IsCandidate: true));
        await SavedAsync(admin, candidate.Id, new(10, [new(setup.Brand.Id, null, 5), new(null, setup.Category.Id, 7)]));
        using var writer = await SignedInAsync(admin, CrmPermissions.QuotesManage);

        var answer = await ResolvedAsync(writer, candidate.Id, ofBrand.Id, ofChild.Id, general.Id, ofBrand.Id, Guid.NewGuid());
        Assert.Equal(
            new QuoteCardDiscount[]
            {
                new(ofBrand.Id, 5, DiscountSource.Brand, $"Marka: {setup.Brand.Name}"), new(ofChild.Id, 7, DiscountSource.Category, $"Kategori: {setup.Category.Name}"),
                new(general.Id, 10, DiscountSource.General, "Genel iskonto"),
            }.OrderBy(d => d.Percent),
            answer.OrderBy(d => d.Percent));
        Assert.Empty(await ResolvedAsync(writer, await admin.CreateCustomerAsync(), ofBrand.Id));
        Assert.Empty(await ResolvedAsync(writer, candidate.Id));
        using var tooMany = await writer.PostAsJsonAsync($"{Quotes}/discounts", new QuoteDiscountsRequest(candidate.Id, [.. Enumerable.Range(0, 201).Select(_ => Guid.NewGuid())]), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await writer.GetAsync(Discounts(candidate.Id), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await writer.PutAsJsonAsync(Discounts(candidate.Id), new SaveCustomerDiscountsRequest(50), Ct)).StatusCode);
        using var viewer = await SignedInAsync(admin, CrmPermissions.QuotesView, CrmPermissions.DiscountsManage);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync($"{Quotes}/discounts", new QuoteDiscountsRequest(candidate.Id, [ofBrand.Id]), Ct)).StatusCode);
        Assert.Equal(10, (await ReadAsync(viewer, candidate.Id)).GeneralPercent);
    }

    /// <summary>What the editor said is stored and copied; a later rule changes nothing that is written.</summary>
    [Fact]
    public async Task The_source_of_a_line_is_kept_as_it_was_and_goes_into_a_revision()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (party, setup) = (await admin.CreateCustomerAsync(), await admin.CreateSetupAsync());
        var card = await admin.CreateProductAsync(setup.ProductRequest("6204"));
        await SavedAsync(admin, party, new(5));
        SaveQuoteLine line = new(
            card.Id, "Rulman", 1, setup.Unit.Id, "TRY", 20, 100, 5, 95,
            Alternatives:
            [
                new(null, "Muadil", "TRY", 20, 100, 30, 70, DiscountSource: DiscountSource.Manual, DiscountSourceText: "Marka: X"),
                new(null, "Fiyatsız", "TRY", 20, NetPrice: 70, DiscountSource: DiscountSource.Manual),
            ],
            DiscountSource: DiscountSource.General, DiscountSourceText: " Genel iskonto ");
        var made = await admin.CreateQuoteAsync(Form(party, line));
        (DiscountSource, string?)[] expected = [(DiscountSource.General, "Genel iskonto"), (DiscountSource.Manual, null), (DiscountSource.None, null)];
        Assert.Equal(expected, Sources(made));

        await SavedAsync(admin, party, new(50, RowVersion: (await ReadAsync(admin, party)).RowVersion));
        var sent = await admin.SentAsync(made);
        Assert.Equal((95m, 5m), (sent.Current.Lines[0].NetPrice, sent.Current.Lines[0].DiscountPercent));
        var revised = await admin.DoneAsync(sent, "revisions", sent.RowVersion);
        Assert.Equal(2, revised.Current.No);
        Assert.Equal(expected, Sources(revised));
        Assert.Equal((95m, 5m), (revised.Current.Lines[0].NetPrice, revised.Current.Lines[0].DiscountPercent));

        // The case of a letter alone is a change of what was sent.
        Assert.Equal(50001, (await Assert.ThrowsAsync<SqlException>(() => ReportingModuleTests.ScalarAsync(
            factory, $"UPDATE crm.QuoteLines SET DiscountSourceText = LOWER(DiscountSourceText) WHERE Id = '{sent.Current.Lines[0].Id}'; SELECT 1"))).Number);
    }

    [Fact]
    public async Task An_unknown_source_and_one_too_long_are_refused_at_their_line()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (party, unit) = (await admin.CreateCustomerAsync(), (await admin.CreateUnitAsync()).Id);
        var line = Text(unit) with { ListPrice = 90, DiscountPercent = 0 };

        foreach (var wrong in new[] { line with { DiscountSource = (DiscountSource)9 }, line with { DiscountSource = DiscountSource.Brand, DiscountSourceText = new('x', 151) } })
        {
            using var refused = await admin.PostAsJsonAsync(Quotes, Form(party, line, wrong), Ct);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.True((await StockOperationTestData.ProblemAsync(refused)).GetProperty("errors").TryGetProperty("lines[1].discountSource", out _));
        }
    }

    [Fact]
    public async Task Only_the_branch_manager_and_the_administrator_manage_discounts_at_first()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var definition = Assert.Single(factory.Services.GetServices<PermissionDefinition>(), d => d.Key == CrmPermissions.DiscountsManage);
        var roles = (await admin.GetFromJsonAsync<List<RoleSummary>>("/api/roles", Ct))!;

        Assert.Equal(("CRM", "Müşteri İskontoları", "Yönet"), (definition.Module, definition.Feature, definition.Action));
        string[] expected = [StartingRoles.Administrator, StartingRoles.BranchManager];
        Assert.Equal(
            expected.Order(StringComparer.Ordinal),
            roles.Where(r => r.Permissions.Any(g => g.Key == CrmPermissions.DiscountsManage)).Select(r => r.Name).Order(StringComparer.Ordinal));
    }

    private static IEnumerable<(DiscountSource, string?)> Sources(QuoteDetail quote) =>
        quote.Current.Lines[0].Alternatives.Prepend(quote.Current.Lines[0]).Select(l => (l.DiscountSource, l.DiscountSourceText));

    private static async Task<CustomerDiscountsInfo> ReadAsync(HttpClient client, Guid party) => (await client.GetFromJsonAsync<CustomerDiscountsInfo>(Discounts(party), Ct))!;

    private static async Task<CustomerDiscountsInfo> SavedAsync(HttpClient client, Guid party, SaveCustomerDiscountsRequest request)
    {
        using var response = await client.PutAsJsonAsync(Discounts(party), request, Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<CustomerDiscountsInfo>(Ct))!;
    }

    private static async Task<List<QuoteCardDiscount>> ResolvedAsync(HttpClient client, Guid party, params Guid[] cards)
    {
        using var response = await client.PostAsJsonAsync($"{Quotes}/discounts", new QuoteDiscountsRequest(party, cards), Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<List<QuoteCardDiscount>>(Ct))!;
    }

    private async Task<HttpClient> SignedInAsync(HttpClient admin, params string[] permissions) =>
        (await factory.SignedInWithAsync(admin, "iskonto." + Guid.NewGuid().ToString("N")[..8], permissions)).Client;
}

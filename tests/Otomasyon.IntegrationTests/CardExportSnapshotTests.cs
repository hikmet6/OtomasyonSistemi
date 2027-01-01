using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Catalog;
using Otomasyon.Modules.Catalog.Belts;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Parties.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The Excel files of shelves, cards, min-max levels, base codes, parties and quotes, read page by page: every page comes from one
/// snapshot, and rows with the same code stand in one order, so no row is in the file twice and none is missing.
/// </summary>
public sealed class CardExportSnapshotTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A row that sorts before the first page is written while the file is read; it would push the last row of that page to the next one.</summary>
    [Theory]
    [InlineData("raflar")]
    [InlineData("urun-kartlari")]
    [InlineData("urun-kartlari", true)]
    [InlineData("min-maks")]
    [InlineData("ana-kodlar")]
    [InlineData("ana-kodlar", true)]
    [InlineData("cariler")]
    [InlineData("teklifler")]
    public async Task The_lists_are_read_as_they_stood_at_the_first_page(string key, bool beltSearch = false)
    {
        var admin = await factory.SignedInAsAdministratorAsync();
        var mark = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var setup = await admin.CreateSetupAsync();
        var branch = await admin.CreateBranchAsync();
        if (beltSearch)
        {
            setup = setup with { Category = await admin.CreateCategoryAsync(scheme: CodeScheme.Belt) };
        }

        async Task WriteAsync(string first)
        {
            switch (key)
            {
                case "raflar":
                    await InventoryTestData.CreateBinAsync(admin, branch.Id, first + "-01");
                    break;
                case "cariler":
                    await admin.PostAsync<PartySummary>("/api/parties", new SavePartyRequest($"{first} {mark}", PartyKind.Company, IsCustomer: true));
                    break;
                case "teklifler":
                    await admin.CreateQuoteAsync(QuoteTestData.Form(await admin.CreateCustomerAsync()) with { Subject = $"{first} {mark}" });
                    break;
                case "ana-kodlar" when !beltSearch:
                    await admin.PostAsync<BaseCodeSummary>("/api/base-codes", new SaveBaseCodeRequest(first + mark, setup.Category.Id));
                    break;
                case "ana-kodlar":
                    await admin.PostAsync<BaseCodeSummary>("/api/base-codes", new SaveBaseCodeRequest(await ProfileAsync(first) + " 1350", setup.Category.Id));
                    break;
                default:
                    var code = beltSearch ? await ProfileAsync(first) + " 1350" : first + mark;
                    await admin.CreateProductAsync(setup.ProductRequest(code) with { LocationLevels = [new LocationLevel(branch.Id, 1, 5)] });
                    break;
            }
        }

        async Task<string> ProfileAsync(string first)
        {
            var code = first + mark;
            await admin.CreateBeltProfileAsync(new SaveBeltProfileRequest(code, BeltKind.Classic, BeltStructure.Plain, 71, null, BeltLengthType.Li));
            return code;
        }

        foreach (var first in new[] { "QB", "QC", "QD" })
        {
            await WriteAsync(first);
        }

        var asked = key switch
        {
            "raflar" => new Dictionary<string, string> { ["branchId"] = branch.Id.ToString() },
            "cariler" or "teklifler" => new() { ["q"] = mark },
            _ => new() { ["categoryId"] = setup.Category.Id.ToString() },
        };
        if (beltSearch)
        {
            asked["q"] = "71x1350";
        }

        static IEnumerable<string> Texts(List<IReadOnlyList<object?>> rows) => rows.Select(r => string.Join('|', r));
        var before = await ReadAsync(admin, key, asked, 100);
        var paged = await ReadAsync(admin, key, asked, 2, () => WriteAsync("QA"));

        Assert.Equal(3, before.Count);
        Assert.Equal(Texts(before), Texts(paged));
        Assert.Equal(4, (await ReadAsync(admin, key, asked, 100)).Count);
    }

    /// <summary>
    /// A base code is unique in its category only: the same code of several categories needs an order of its own at a page's
    /// border. The query is read as text, since SQL Server mostly happens to answer in that order without being asked.
    /// </summary>
    [Fact]
    public async Task The_same_base_code_of_several_categories_stands_in_one_order()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var (query, _) = await BaseCodeEndpoints.QueryAsync(
            "6204", null, null, null, null, scope.ServiceProvider.GetRequiredService<CatalogDbContext>(), scope.ServiceProvider.GetRequiredService<BeltSearch>(), Ct);

        Assert.Matches(@"ORDER BY \[\w+\]\.\[Code\], \[\w+\]\.\[Id\]\s+OFFSET", query!.Skip(1).Take(1).ToQueryString());
    }

    /// <summary>Reads as the engine does, with <paramref name="betweenPages"/> after the first page.</summary>
    private async Task<List<IReadOnlyList<object?>>> ReadAsync(
        HttpClient admin, string key, Dictionary<string, string> asked, int take, Func<Task>? betweenPages = null)
    {
        var me = (await admin.GetFromJsonAsync<CurrentUserResponse>("/api/auth/me", Ct))!;
        return await AsUser.RunAsync(factory, me.Id, async services =>
        {
            var source = services.GetServices<IExportSource>().Single(x => x.Key == key);
            var context = new ExportContext(services.GetRequiredService<IImportPermissions>(), asked);
            var rows = new List<IReadOnlyList<object?>>();
            IReadOnlyList<IReadOnlyList<object?>> page;
            do
            {
                page = await source.ReadPageAsync(context, rows.Count, take, Ct);
                if (rows.Count == 0 && betweenPages is not null)
                {
                    await betweenPages();
                }

                rows.AddRange(page);
            }
            while (page.Count == take);

            return rows;
        });
    }
}

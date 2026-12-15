using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Catalog.Writing;

namespace Otomasyon.IntegrationTests;

/// <summary>The card writer's bulk path (issue 13, step 7): block numbers per category, the dry-run check, races and all-or-nothing calls.</summary>
public sealed class ProductWriterBulkTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Cards_of_two_categories_take_their_own_numbers_and_share_an_opened_base_code()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var first = await admin.CreateSetupAsync();
        var second = await admin.CreateCategoryAsync();

        await using var scope = factory.Services.CreateAsyncScope();
        var writer = scope.ServiceProvider.GetRequiredService<ProductWriter>();
        var results = await writer.CreateManyAsync(
            [first.ProductRequest("6204 2RS"), first.ProductRequest("6204-ZZ") with { CategoryId = second.Id }, first.ProductRequest("6204 ZZ"),
             first.ProductRequest("6305") with { CategoryId = second.Id }, first.ProductRequest("6206", "Rulman")],
            canSetPrice: true, Ct);
        var opened = writer.OpenedBaseCodes.Select(o => o.Code).ToList();
        await writer.BulkFinishedAsync(Ct);

        Assert.All(results, r => Assert.Null(r.Error));
        var cards = results.Select(r => r.Product!).ToList();
        Assert.Equal(
            [$"{first.Category.CodePrefix}-000001", $"{second.CodePrefix}-000001", $"{first.Category.CodePrefix}-000002", $"{second.CodePrefix}-000002", $"{first.Category.CodePrefix}-000003"],
            cards.Select(c => c.InternalCode));
        Assert.Equal(cards[0].BaseCodeId, cards[2].BaseCodeId);
        Assert.NotEqual(cards[0].BaseCodeId, cards[1].BaseCodeId);
        Assert.Equal(["6204", "6204", "6305", "6206"], opened);
        var fetched = await admin.GetFromJsonAsync<ProductSummary>($"/api/products/{cards[4].Id}", Ct);
        Assert.Equal(("6206", "Rulman"), (fetched!.Designation, fetched.Name));
    }

    [Fact]
    public async Task The_check_writes_nothing_and_takes_no_number()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var before = await DatabaseSnapshot.TakeAsync(factory);

        await using var scope = factory.Services.CreateAsyncScope();
        var writer = scope.ServiceProvider.GetRequiredService<ProductWriter>();
        var pendingBrand = Guid.CreateVersion7();
        var results = await writer.ValidateManyAsync(
            [new BulkCard(setup.ProductRequest("6205")), new BulkCard(setup.ProductRequest("6205 ZZ") with { BrandId = pendingBrand }),
             new BulkCard(setup.ProductRequest("6206") with { UnitId = Guid.NewGuid() })],
            canSetPrice: true, new HashSet<Guid> { pendingBrand }, Ct);

        Assert.Empty(DatabaseSnapshot.Changed(before, await DatabaseSnapshot.TakeAsync(factory)));
        Assert.Null(results[0].Error);
        Assert.Null(results[1].Error);
        Assert.Equal("unitId", results[2].Error?.Field);
        Assert.Equal(["6205"], writer.OpenedBaseCodes.Select(o => o.Code));

        var created = await admin.CreateProductAsync(setup.ProductRequest("6207"));
        Assert.Equal($"{setup.Category.CodePrefix}-000001", created.InternalCode);
    }

    [Fact]
    public async Task One_refused_card_refuses_the_call_and_a_card_taken_meanwhile_comes_back_as_existing()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var writer = scope.ServiceProvider.GetRequiredService<ProductWriter>();

        var refused = await writer.CreateManyAsync(
            [setup.ProductRequest("7204 B", "İyi") with { Barcodes = ["8690000000001"] }, setup.ProductRequest("7205 B") with { Barcodes = ["8690000000001"] }],
            canSetPrice: true, Ct);
        Assert.Null(refused[0].Error);
        Assert.Contains("dosyada başka bir kartta", refused[1].Error?.Message, StringComparison.Ordinal);
        Assert.Equal(0, await CountAsync(setup.Brand.Id));

        var taken = await admin.CreateProductAsync(setup.ProductRequest("7206-B"));
        var written = await writer.CreateManyAsync([setup.ProductRequest("7204 B"), setup.ProductRequest("7206 B")], canSetPrice: true, Ct);

        Assert.Null(written[0].Error);
        Assert.True(written[1].Exists);
        Assert.Equal(2, await CountAsync(setup.Brand.Id));
        Assert.Equal($"{setup.Category.CodePrefix}-000001", taken.InternalCode);
        Assert.Equal($"{setup.Category.CodePrefix}-000002", written[0].Product!.InternalCode);
    }

    [Fact]
    public async Task A_block_taken_and_not_used_is_skipped_never_given_again()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();

        var lost = await db.NextNumbersAsync(setup.Category.Id, 5, Ct);
        var card = await admin.CreateProductAsync(setup.ProductRequest("3204"));
        var block = await db.NextNumbersAsync(setup.Category.Id, 3, Ct);

        Assert.Equal([1, 2, 3, 4, 5], lost);
        Assert.Equal($"{setup.Category.CodePrefix}-000006", card.InternalCode);
        Assert.Equal([7, 8, 9], block);
    }

    [Fact]
    public async Task An_update_through_the_bulk_path_changes_the_card_and_keeps_its_number()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var card = await admin.CreateProductAsync(setup.ProductRequest("2204", "Eski"));
        await using var scope = factory.Services.CreateAsyncScope();
        var writer = scope.ServiceProvider.GetRequiredService<ProductWriter>();

        var results = await writer.WriteManyAsync([new BulkCard(setup.ProductRequest("2204", "Yeni") with { Note = "Excel" }, card.Id)], canSetPrice: true, Ct);

        Assert.Null(results[0].Error);
        var after = await admin.GetFromJsonAsync<ProductSummary>($"/api/products/{card.Id}", Ct);
        Assert.Equal(("Yeni", "Excel", card.InternalCode), (after!.Name, after.Note, after.InternalCode));
        Assert.NotEqual(card.RowVersion, after.RowVersion);
    }

    /// <summary>
    /// Issue 13's measurement: 50,000 numbers one by one (today's path) against blocks of 500. Explicit
    /// (<c>--filter-class "*ProductWriterBulkTests" --explicit only</c>); writes <c>otomasyon-counter.txt</c> to the temp folder.
    /// </summary>
    [Fact]
    public async Task Barcodes_and_suppliers_are_read_once_per_call_not_once_per_card()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        using var created = await admin.PostAsJsonAsync(
            "/api/parties", new Otomasyon.Modules.Parties.Contracts.SavePartyRequest("Toplu Tedarikçi", Otomasyon.Modules.Parties.Contracts.PartyKind.Company, IsSupplier: true), Ct);
        var supplier = (await created.Content.ReadFromJsonAsync<Otomasyon.Modules.Parties.Contracts.PartySummary>(Ct))!;

        async Task<(int Catalog, int Parties)> CheckAsync(int count, string prefix)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var writer = scope.ServiceProvider.GetRequiredService<ProductWriter>();
            List<BulkCard> cards = [.. Enumerable.Range(0, count).Select(i => new BulkCard(setup.ProductRequest($"6204 {prefix}{i}") with
            {
                Barcodes = [$"{prefix}-A-{i}", $"{prefix}-B-{i}"],
                PreferredSupplierId = supplier.Id,
            }))];

            // The reference tables and the dictionary are read on the first call; count a second call of the same phase.
            await writer.ValidateManyAsync([new BulkCard(setup.ProductRequest($"6204 W{prefix}") with { PreferredSupplierId = supplier.Id })], canSetPrice: true, null, Ct);
            using var catalog = new CommandCounter(factory, "CatalogDbContext");
            using var parties = new CommandCounter(factory, "PartiesDbContext");
            var results = await writer.ValidateManyAsync(cards, canSetPrice: true, null, Ct);
            Assert.All(results, r => Assert.Null(r.Error));
            return (catalog.Count, parties.Count);
        }

        var few = await CheckAsync(3, "QA");
        var many = await CheckAsync(60, "QB");

        Assert.Equal(few, many);
    }

    [Fact]
    public async Task Updates_carrying_their_base_code_are_checked_without_a_query_per_card()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var saved = new List<ProductSummary>();
        for (var i = 0; i < 40; i++)
        {
            saved.Add(await admin.CreateProductAsync(setup.ProductRequest($"62{i:00}")));
        }

        async Task<int> CheckAsync(IEnumerable<ProductSummary> cards)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var writer = scope.ServiceProvider.GetRequiredService<ProductWriter>();
            List<BulkCard> updates = [.. cards.Select(p => new BulkCard(setup.ProductRequest(p.Designation, p.Name + " (güncel)") with { BaseCodeId = p.BaseCodeId }, p.Id))];
            await writer.ValidateManyAsync([updates[0]], canSetPrice: true, null, Ct);
            using var catalog = new CommandCounter(factory, "CatalogDbContext");
            var results = await writer.ValidateManyAsync(updates, canSetPrice: true, null, Ct);
            Assert.All(results, r => Assert.Null(r.Error));
            return catalog.Count;
        }

        Assert.Equal(await CheckAsync(saved.Take(3)), await CheckAsync(saved));
    }

    [Fact(Explicit = true)]
    public async Task Measure_one_by_one_numbers_against_blocks()
    {
        const int Count = 50_000;
        using var admin = await factory.SignedInAsAdministratorAsync();
        var one = await admin.CreateCategoryAsync();
        var block = await admin.CreateCategoryAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();

        var single = Stopwatch.StartNew();
        for (var i = 0; i < Count; i++)
        {
            await db.NextNumberAsync(one.Id, Ct);
        }

        single.Stop();
        var blocks = Stopwatch.StartNew();
        for (var i = 0; i < Count / 500; i++)
        {
            await db.NextNumbersAsync(block.Id, 500, Ct);
        }

        blocks.Stop();
        var report = string.Create(CultureInfo.InvariantCulture,
            $"{Count} numbers one by one: {single.Elapsed.TotalSeconds:0.00} s; in blocks of 500: {blocks.Elapsed.TotalMilliseconds:0} ms; ratio {single.Elapsed / blocks.Elapsed:0}x");
        TestContext.Current.TestOutputHelper?.WriteLine(report);
        await File.WriteAllTextAsync(Path.Combine(Path.GetTempPath(), "otomasyon-counter.txt"), report, Ct);
        Assert.True(single.Elapsed >= blocks.Elapsed * 2, report);
    }

    private async Task<int> CountAsync(Guid brandId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<CatalogDbContext>().Products.CountAsync(p => p.BrandId == brandId, Ct);
    }
}

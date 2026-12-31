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

    /// <summary>SOLID-09 C8: the check's reads are not the write's; what somebody else did in between is seen (ADR 0011).</summary>
    [Fact]
    public async Task What_changed_after_the_check_is_seen_by_the_write_of_the_same_import()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var supplier = await admin.CreatePartyAsync(isSupplier: true);
        var barcode = "ARA-" + Guid.NewGuid().ToString("N")[..8];
        List<BulkCard> supplied = [new(setup.ProductRequest("6401") with { PreferredSupplierId = supplier.Id })];
        List<BulkCard> coded = [new(setup.ProductRequest("6402") with { Barcodes = [barcode] })];
        List<BulkCard> plain = [new(setup.ProductRequest("6403"))];
        await using var scope = factory.Services.CreateAsyncScope();
        var writer = scope.ServiceProvider.GetRequiredService<ProductWriter>();
        Assert.All(await writer.ValidateManyAsync([.. supplied, .. coded, .. plain], canSetPrice: true, null, Ct), r => Assert.Null(r.Error));
        Assert.Equal(["6401", "6402", "6403"], writer.OpenedBaseCodes.Select(o => o.Code));

        await admin.CreateProductAsync(setup.ProductRequest("6403 ZZ") with { Barcodes = [barcode] });
        using (var passive = await admin.PutAsJsonAsync($"/api/parties/{supplier.Id}", new Otomasyon.Modules.Parties.Contracts.SavePartyRequest(
            supplier.Title, supplier.Kind, IsSupplier: true, IsActive: false), Ct))
        {
            Assert.Equal(System.Net.HttpStatusCode.OK, passive.StatusCode);
        }

        Assert.Equal("preferredSupplierId", Assert.Single(await writer.WriteManyAsync(supplied, canSetPrice: true, Ct)).Error?.Field);
        Assert.Equal($"\"{barcode}\" barkodu başka bir kartta kayıtlı.", Assert.Single(await writer.WriteManyAsync(coded, canSetPrice: true, Ct)).Error?.Message);
        Assert.Null(Assert.Single(await writer.WriteManyAsync(plain, canSetPrice: true, Ct)).Error);
        Assert.Empty(writer.OpenedBaseCodes);
        await writer.BulkFinishedAsync(Ct);

        // The brand goes passive between two parts' checks and the write: the write reads the brands again.
        List<BulkCard> branded = [new(setup.ProductRequest("6404"))];
        Assert.Null(Assert.Single(await writer.ValidateManyAsync(branded, canSetPrice: true, null, Ct)).Error);
        using (var passive = await admin.PutAsJsonAsync($"/api/brands/{setup.Brand.Id}", new SaveBrandRequest(setup.Brand.Name, IsActive: false), Ct))
        {
            Assert.Equal(System.Net.HttpStatusCode.OK, passive.StatusCode);
        }

        Assert.Equal("brandId", Assert.Single(await writer.WriteManyAsync(branded, canSetPrice: true, Ct)).Error?.Field);
    }

    /// <summary>SOLID-09 C8: a part's barcodes are read for that part, and the base codes of a refused part were never opened.</summary>
    [Fact]
    public async Task A_refused_part_leaves_no_base_code_behind_and_each_part_reads_the_barcodes_again()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var barcode = "PRC-" + Guid.NewGuid().ToString("N")[..8];
        await using var scope = factory.Services.CreateAsyncScope();
        var writer = scope.ServiceProvider.GetRequiredService<ProductWriter>();

        var first = await writer.WriteManyAsync([new BulkCard(setup.ProductRequest("6411"))], canSetPrice: true, Ct);
        var refused = await writer.WriteManyAsync(
            [new BulkCard(setup.ProductRequest("6412")), new BulkCard(setup.ProductRequest("6413") with { Barcodes = [barcode], UnitId = Guid.NewGuid() })], canSetPrice: true, Ct);
        Assert.Equal(["6411"], writer.OpenedBaseCodes.Select(o => o.Code));
        Assert.Equal([null, "unitId"], refused.Select(r => r.Error?.Field));

        var second = await writer.WriteManyAsync([new BulkCard(setup.ProductRequest("6412 ZZ") with { Barcodes = [barcode] }), new BulkCard(setup.ProductRequest("6411 ZZ"))], canSetPrice: true, Ct);
        var third = await writer.WriteManyAsync([new BulkCard(setup.ProductRequest("6412 2RS") with { Barcodes = [barcode] })], canSetPrice: true, Ct);

        Assert.All(first.Concat(second), r => Assert.Null(r.Error));
        Assert.Equal($"\"{barcode}\" barkodu başka bir kartta kayıtlı.", third[0].Error?.Message);
        Assert.Equal(["6411", "6412"], writer.OpenedBaseCodes.Select(o => o.Code));
        Assert.Equal(first[0].Product!.BaseCodeId, second[1].Product!.BaseCodeId);
        var baseCodes = await admin.GetFromJsonAsync<List<BaseCodeSummary>>($"/api/base-codes?categoryId={setup.Category.Id}", Ct);
        Assert.Equal(["6411", "6412"], baseCodes!.Select(b => b.Code).Order());
    }

    [Fact]
    public async Task A_barcode_given_up_between_two_parts_of_one_import_is_free_for_the_second()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var barcode = "BIR-" + Guid.NewGuid().ToString("N")[..8];
        var holder = await admin.CreateProductAsync(setup.ProductRequest("6431") with { Barcodes = [barcode] });
        await using var scope = factory.Services.CreateAsyncScope();
        var writer = scope.ServiceProvider.GetRequiredService<ProductWriter>();
        List<BulkCard> part = [new(setup.ProductRequest("6432") with { Barcodes = [barcode] })];

        Assert.Equal($"\"{barcode}\" barkodu başka bir kartta kayıtlı.", Assert.Single(await writer.WriteManyAsync(part, canSetPrice: true, Ct)).Error?.Message);
        using (var freed = await admin.PutAsJsonAsync($"/api/products/{holder.Id}", setup.ProductRequest("6431") with { RowVersion = holder.RowVersion }, Ct))
        {
            Assert.Equal(System.Net.HttpStatusCode.OK, freed.StatusCode);
        }

        Assert.Null(Assert.Single(await writer.WriteManyAsync(part, canSetPrice: true, Ct)).Error);
        await writer.BulkFinishedAsync(Ct);
    }

    /// <summary>SOLID-09 C8: what one save from the screen costs, and what a file of one card does.</summary>
    [Fact]
    public async Task A_card_from_the_screen_and_a_card_from_a_file_cost_the_queries_they_cost()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var box = await admin.CreateUnitAsync();
        var supplier = await admin.CreatePartyAsync(isSupplier: true);
        var branch = await admin.CreateBranchAsync();
        var known = await admin.CreateProductAsync(setup.ProductRequest("6420"));
        SaveProductRequest Full(string designation) => setup.ProductRequest(designation) with
        {
            BaseCodeId = known.BaseCodeId,
            PreferredSupplierId = supplier.Id,
            Barcodes = ["SRG-" + Guid.NewGuid().ToString("N")[..8]],
            Units = [new(box.Id, 12)],
            LocationLevels = [new(branch.Id, 1, 2)],
        };

        async Task<(int Catalog, int Parties, int Organization)> CostAsync(Func<ProductWriter, Task> run)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var writer = scope.ServiceProvider.GetRequiredService<ProductWriter>();
            using var catalog = new CommandCounter(factory, "CatalogDbContext");
            using var parties = new CommandCounter(factory, "PartiesDbContext");
            using var organization = new CommandCounter(factory, "OrganizationDbContext");
            await run(writer);
            return (catalog.Count, parties.Count, organization.Count);
        }

        List<(int Catalog, int Parties, int Organization)> costs = [];
        costs.Add(await CostAsync(async writer => Assert.Null((await writer.CreateAsync(Full("6420 ZZ"), canSetPrice: true, Ct)).Error)));
        costs.Add(await CostAsync(async writer => Assert.Null((await writer.CreateAsync(setup.ProductRequest("6421"), canSetPrice: true, Ct)).Error)));
        costs.Add(await CostAsync(async writer => Assert.Null((await writer.ValidateManyAsync([new BulkCard(Full("6420 2RS"))], canSetPrice: true, null, Ct))[0].Error)));
        costs.Add(await CostAsync(async writer => Assert.Null((await writer.WriteManyAsync([new BulkCard(Full("6420 C3"))], canSetPrice: true, Ct))[0].Error)));
        Assert.Equal([(15, 1, 2), (13, 0, 2), (7, 1, 1), (9, 1, 2)], costs);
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

            // The reference tables and the dictionary are read on the first call; count a second call of the same phase. The counters
            // listen from the start: a context that sent a command while nobody did tells no one of the next ones for a while.
            using var catalog = new CommandCounter(factory, "CatalogDbContext");
            using var parties = new CommandCounter(factory, "PartiesDbContext");
            await writer.ValidateManyAsync([new BulkCard(setup.ProductRequest($"6204 W{prefix}") with { PreferredSupplierId = supplier.Id })], canSetPrice: true, null, Ct);
            var before = (Catalog: catalog.Count, Parties: parties.Count);
            var results = await writer.ValidateManyAsync(cards, canSetPrice: true, null, Ct);
            Assert.All(results, r => Assert.Null(r.Error));
            return (catalog.Count - before.Catalog, parties.Count - before.Parties);
        }

        var few = await CheckAsync(3, "QA");
        var many = await CheckAsync(60, "QB");

        // The barcodes; the supplier is known from the first call.
        Assert.Equal((1, 0), few);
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
            using var catalog = new CommandCounter(factory, "CatalogDbContext");
            await writer.ValidateManyAsync([updates[0]], canSetPrice: true, null, Ct);
            var before = catalog.Count;
            var results = await writer.ValidateManyAsync(updates, canSetPrice: true, null, Ct);
            Assert.All(results, r => Assert.Null(r.Error));
            return catalog.Count - before;
        }

        var few = await CheckAsync(saved.Take(3));
        Assert.NotEqual(0, few);
        Assert.Equal(few, await CheckAsync(saved));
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

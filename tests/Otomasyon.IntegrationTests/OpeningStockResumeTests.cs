using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.SharedKernel.Excel;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The opening stock import stopped half-way (issue 14, K1 and K9): the parts written stay, the report says how to
/// finish, and the same file uploaded again writes only the parts that were not written.
/// </summary>
public sealed class OpeningStockResumeTests(PostingProbeApiFactory factory) : IClassFixture<PostingProbeApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly string[] Headers = ["Marka", "Kategori", "Tam kod", "Miktar", "Birim", "Raf kodu", "Lokasyon kodu"];

    [Fact]
    public async Task A_write_stopped_in_the_third_part_is_finished_by_the_same_file_without_counting_twice()
    {
        var world = await StockWorld.CreateAsync(factory, true);
        var rows = Enumerable.Range(0, 1500).Select(i => new[]
        {
            world.Brand.Name, world.Bearings.CodePrefix, $"8{i % 60:D3}", (1 + (i % 5)).ToString(CultureInfo.InvariantCulture), world.Piece.Name,
            $"R{i % 30:D2}", world.Branch.Code,
        }).ToArray();
        var file = ExcelTestData.Xlsx(Headers, rows);
        var total = rows.Sum(r => decimal.Parse(r[3], CultureInfo.InvariantCulture));

        // The first two postings pass; the third throws inside its transaction.
        factory.Probe.Next(_ =>
        {
            factory.Probe.Next(_ =>
            {
                factory.Probe.Next(_ => throw new InvalidOperationException("Parça 3 yazılırken düştü."));
                return Task.CompletedTask;
            });
            return Task.CompletedTask;
        });
        var stopped = await world.Admin.ImportAsync("acilis-stogu", file);
        var afterStop = await QuantityAsync(world.Branch.Id);

        var finished = await world.Admin.ImportAsync("acilis-stogu", file);
        var again = await world.Admin.ImportAsync("acilis-stogu", file);

        Assert.Equal(1000, stopped.Written);
        Assert.StartsWith("1000 satır yazıldı, sonra yazma sırasında beklenmeyen bir hata oldu", stopped.Stopped, StringComparison.Ordinal);
        Assert.Contains("aynı dosyayı yeniden deneyip yazarak tamamlayın", stopped.Stopped, StringComparison.Ordinal);
        Assert.Equal(rows.Take(1000).Sum(r => decimal.Parse(r[3], CultureInfo.InvariantCulture)), afterStop);
        Assert.True((500, 1000, null) == (finished.Written, finished.Unchanged, finished.Stopped), finished.Stopped + finished.Describe());
        Assert.Equal((0, 1500), (again.Written, again.Unchanged));
        Assert.Equal(total, await QuantityAsync(world.Branch.Id));
        Assert.Equal(1500, await LedgerLinesAsync(finished.ImportId));
    }

    [Fact]
    public async Task A_resume_on_another_day_writes_blank_dates_with_the_opening_date_of_the_parts_written()
    {
        var world = await StockWorld.CreateAsync(factory, true);
        var rows = Enumerable.Range(0, 1000).Select(i => new[]
        {
            world.Brand.Name, world.Bearings.CodePrefix, $"9{i % 40:D3}", "1", world.Piece.Name, $"R{i % 10:D2}", world.Branch.Code,
        }).ToArray();
        var file = ExcelTestData.Xlsx(Headers, rows);
        var today = Otomasyon.SharedKernel.IstanbulTime.DayOf(DateTimeOffset.UtcNow);
        var started = today.AddDays(-10);

        factory.Probe.Next(_ =>
        {
            factory.Probe.Next(_ => throw new InvalidOperationException("Parça 2 yazılırken düştü."));
            return Task.CompletedTask;
        });
        var stopped = await world.Admin.ImportAsync("acilis-stogu", file, "&" + ImportTexts.OpeningDateQuery(started));
        var dry = await world.Admin.TryAsync("acilis-stogu", file, "&" + ImportTexts.OpeningDateQuery(today));
        var finished = await world.Admin.ImportAsync("acilis-stogu", file, "&" + ImportTexts.OpeningDateQuery(today));

        Assert.Equal(500, stopped.Written);
        var day = started.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        var carried = OpeningStockImportTemplate.ResumedDateNote(started, today);
        Assert.Contains(carried, dry.Notes);
        Assert.Contains($"Açılış tarihi {day}: Giriş tarihi boş satırlara yazılır.", dry.Notes);
        Assert.True((500, null) == (finished.Written, finished.Stopped), finished.Stopped + finished.Describe());
        Assert.Contains(carried, finished.Notes);
        Assert.Equal([started], await ReceiptDatesAsync(finished.ImportId));

        // N-b: once every part is written nothing remains to date, so a later upload says nothing about it.
        var again = await world.Admin.TryAsync("acilis-stogu", file, "&" + ImportTexts.OpeningDateQuery(today));
        Assert.Equal(1000, again.Unchanged);
        Assert.DoesNotContain(again.Notes, note => note.StartsWith("Bu aktarımın yazılmış satırları", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_first_part_refused_after_opening_its_cards_leaves_them_findable_and_the_same_file_writes_once()
    {
        var world = await StockWorld.CreateAsync(factory, true);
        var code = $"8{Random.Shared.Next(1000, 9999)} YENİ";
        var file = ExcelTestData.Xlsx(
            Headers,
            [world.Brand.Name, world.Bearings.CodePrefix, code, "4", world.Piece.Name, "ZQ01", world.Branch.Code],
            [world.Brand.Name, world.Bearings.CodePrefix, code + " C3", "2", world.Piece.Name, "ZQ01", world.Branch.Code]);

        factory.Probe.Next(_ => throw new InvalidOperationException("Parça 1 yazılırken düştü."));
        var stopped = await world.Admin.ImportAsync("acilis-stogu", file);
        var search = await world.Admin.GetStringAsync($"/api/search?q={Uri.EscapeDataString(code)}", Ct);
        var finished = await world.Admin.ImportAsync("acilis-stogu", file);

        Assert.Equal(0, stopped.Written);
        Assert.StartsWith("Hiçbir satır yazılmadı", stopped.Stopped, StringComparison.Ordinal);
        Assert.Contains("2 yeni kart açıldı.", stopped.Notes);
        Assert.Contains("1 yeni raf açıldı.", stopped.Notes);
        Assert.Contains(code, search, StringComparison.Ordinal);

        // K10: the cards and the shelf the refused part opened are found again; the stock is written once.
        Assert.True((2, null) == (finished.Written, finished.Stopped), finished.Stopped + finished.Describe());
        Assert.DoesNotContain(finished.Notes, n => n.Contains("yeni kart", StringComparison.Ordinal) || n.Contains("yeni raf", StringComparison.Ordinal));
        Assert.Equal(6m, await QuantityAsync(world.Branch.Id));
        Assert.Equal(2, await LedgerLinesAsync(finished.ImportId));
    }

    [Fact]
    public async Task Where_the_count_lock_lets_goods_in_a_row_on_a_counted_shelf_is_written()
    {
        // This API runs with Inventory:CountLock:BlocksEntry = false.
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        await world.SetCountLockAsync("AA01", Guid.NewGuid());

        var report = await world.Admin.ImportAsync("acilis-stogu", ExcelTestData.Xlsx(
            Headers, [world.Brand.Name, world.Bearings.CodePrefix, "8801", "3", world.Piece.Name, "AA01", world.Branch.Code]));

        Assert.True((1, null) == (report.Written, report.Stopped), report.Stopped + report.Describe());
        Assert.Equal(3m, await QuantityAsync(world.Branch.Id));
    }

    private async Task<List<DateOnly>> ReceiptDatesAsync(Guid importId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        return await db.Batches.Where(b => b.SourceDocumentKind == DocumentKind.OpeningImport && b.SourceDocumentId == importId)
            .Select(b => b.ReceiptDate).Distinct().ToListAsync(Ct);
    }

    private async Task<decimal> QuantityAsync(Guid branchId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        return await db.StockQuants.Where(q => q.BranchId == branchId).SumAsync(q => q.Quantity, Ct);
    }

    private async Task<int> LedgerLinesAsync(Guid importId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        return await db.StockMovements.Where(m => m.DocumentKind == DocumentKind.OpeningImport && m.DocumentId == importId).SelectMany(m => m.Lines).CountAsync(Ct);
    }
}

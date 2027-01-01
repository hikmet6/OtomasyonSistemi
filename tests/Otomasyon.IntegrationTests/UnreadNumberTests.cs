using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Web.Ui.Catalog;
using Otomasyon.Web.Ui.Equivalence;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Organization;
using Otomasyon.Web.Ui.Pages.Catalog;
using Otomasyon.Web.Ui.Pages.Receiving;
using Otomasyon.Web.Ui.Parties;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// T2-06, A-1: a number box whose text is no number has no value, and a page must not save that as an empty box. The save asks
/// <see cref="UnreadNumbers"/> first; the first test holds that for every page there is, the others show it on the pages where
/// it was found and on a filter.
/// </summary>
public sealed partial class UnreadNumberTests
{
    /// <summary>
    /// Every page, dialog and part with a decimal box or the box of a shelf (T2-09; one that filters a list saves nothing): whichever of its methods calls something that writes asks first. A part
    /// that only draws the boxes of its page (a line's price) has no such method and no guard of its own.
    /// </summary>
    [Fact]
    public void Every_write_of_a_page_with_a_decimal_box_asks_for_unread_numbers_first()
    {
        var writes = typeof(ICatalogClient).Assembly.GetTypes()
            .Where(t => t.IsInterface && t.Name.EndsWith("Client", StringComparison.Ordinal))
            .SelectMany(t => t.GetMethods()).Select(m => m.Name)
            .Where(n => !Reads().IsMatch(n)).Distinct().ToList();
        var write = new Regex($@"await (Client|Counts|Operations|Stock|Orders|Picking|Putaway|Receipts|Transfers|Crm)\.({string.Join('|', writes)})\(");

        List<string> guarded = [], open = [];
        foreach (var file in RepoFiles.UiPages().Where(f => Boxes().IsMatch(File.ReadAllText(f)) && !IsTransferStep(File.ReadAllText(f))))
        {
            var name = Path.GetFileName(file);
            foreach (var method in Methods().Split(File.ReadAllText(file)).Where(m => write.IsMatch(m)))
            {
                var asks = method.IndexOf("Unread.StopAsync(", StringComparison.Ordinal);
                (asks >= 0 && asks < write.Match(method).Index ? guarded : open).Add($"{name}: {method.Split('\n')[0].Trim()}");
            }
        }

        Assert.Empty(open);
        Assert.True(guarded.Select(g => g.Split(':')[0]).Distinct().Count() >= 25, string.Join('\n', guarded));
    }

    /// <summary>
    /// The windows of a transfer send in their common base, which asks for all of them. The report pages (T2-11) have one too, which gives no
    /// list while a filter cannot be read; the other two filters do the same themselves.
    /// </summary>
    [Fact]
    public void Every_page_with_a_decimal_box_knows_the_unread_numbers()
    {
        // CountsPage has a shelf box only, and starts no count without a shelf.
        string[] parts = ["CountsPage.razor", "LinePriceFields.razor", "PickChoice.razor", "PutBackFields.razor", "QuantityField.razor", "QuoteLineRow.razor", "QuoteOrderRowFields.razor"];
        var unaware = RepoFiles.UiPages()
            .Where(f => File.ReadAllText(f) is var text && Boxes().IsMatch(text) && !text.Contains("Unread.", StringComparison.Ordinal)
                && !IsTransferStep(text) && !text.Contains("@inherits ReportListPage<", StringComparison.Ordinal))
            .Select(Path.GetFileName);

        Assert.Equal(parts, unaware.Order(StringComparer.Ordinal));
        Assert.Contains("Unread.StopAsync(MudDialog)", File.ReadAllText(Path.Combine(RepoFiles.WebUi, "Pages", "Transfers", "TransferStepDialog.cs")), StringComparison.Ordinal);
        Assert.Contains("(Unread.Any(null) ? UnreadMessage : null)", File.ReadAllText(Path.Combine(RepoFiles.WebUi, "Reports", "ReportListPage.cs")), StringComparison.Ordinal);
    }

    /// <summary>A card with a list price: "12,5x" typed over it saved the card without one.</summary>
    [Fact]
    public async Task A_card_is_not_saved_without_the_list_price_nobody_could_read()
    {
        var (category, brand, unit) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var card = new ProductSummary(
            Guid.NewGuid(), "RLM-1", category, null, brand, "6204 ZZ", "6204ZZ", "Rulman", unit, TrackingType.None, null, 100, "TRY", null, true, [], [], [], [], DateTimeOffset.UnixEpoch, null, [1]);
        List<SaveProductRequest> saved = [];
        await using var screen = ComponentRenderer.CreateFor([], services =>
        {
            services.AddSingleton(Fake.Of<ICatalogClient>((name, args) => Task.FromResult<object>(name switch
            {
                nameof(ICatalogClient.SearchBaseCodesAsync) => ApiResult<IReadOnlyList<BaseCodeSummary>>.Success([]),
                nameof(ICatalogClient.UpdateProductAsync) => Save((SaveProductRequest)args[1]!),
                _ => throw new NotSupportedException(name),
            })));
            services.AddSingleton(Fake.Of<IEquivalenceClient>((_, _) => Task.FromResult<object>(ApiResult<ProductEquivalents>.Failed(["okunamadı"]))));
            services.AddSingleton(Fake.Of<IPartiesClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<IOrganizationClient>((_, _) => Task.FromResult<object>(ApiResult<IReadOnlyList<BranchInfo>>.Success([]))));
        });
        object Save(SaveProductRequest request)
        {
            saved.Add(request);
            return ApiResult<ProductSummary>.Success(card);
        }

        await screen.ShowAsync<MudDialogProvider>([]);
        await screen.RunAsync(() => screen.Service<IDialogService>().ShowAsync<ProductFormDialog>("Kart", new DialogParameters
        {
            ["Product"] = card, ["CanSeePrice"] = true, ["Brands"] = new[] { new BrandSummary(brand, "SKF", true) }, ["Units"] = Array.Empty<UnitSummary>(),
        }));

        await screen.TypeAsync("Liste fiyatı", "12,5x");
        await screen.ClickAsync("Kaydet");
        Assert.Empty(saved);

        await screen.TypeAsync("Liste fiyatı", "₺12,5");
        await screen.ClickAsync("Kaydet");
        Assert.Equal(12.5m, Assert.Single(saved).ListPrice);
    }

    /// <summary>A receipt line is saved without a price when none was typed, but not when the typed one could not be read.</summary>
    [Fact]
    public async Task A_receipt_line_is_not_saved_without_the_price_nobody_could_read()
    {
        List<SaveReceiptLineRequest> saved = [];
        await using var screen = ComponentRenderer.CreateFor([], services =>
        {
            services.AddSingleton(Fake.Of<IReceiptsClient>((_, args) =>
            {
                saved.Add((SaveReceiptLineRequest)args[2]!);
                return Task.FromResult<object>(ApiResult<ReceiptDetail>.Failed(["Kaydedilemedi."]));
            }));
            services.AddSingleton(Fake.Of<IStockOperationsClient>((_, _) => Task.FromResult<object>(ApiResult<ProductStockForm>.Failed(["okunamadı"]))));
            services.AddSingleton(Fake.Of<ICatalogClient>((name, _) => throw new NotSupportedException(name)));
        });
        var line = new ReceiptLineDetail(Guid.NewGuid(), 1, Guid.NewGuid(), "RLM-1", "6204", "Adet", false, null, null, null, 10, null, null, "v") { UnitPrice = 90, Currency = "TRY" };
        var receipt = new ReceiptDetail(
            Guid.NewGuid(), "MK-000001", Guid.NewGuid(), "DEPO", Guid.NewGuid(), "Tedarikçi", null, new DateOnly(2026, 12, 1), null, ReceiptStatus.AwaitingControl, "Kontrol bekliyor",
            null, null, null, null, null, null, DateTimeOffset.UnixEpoch, null, "v", true, false, ShowsPrice: true, [line], []);

        await screen.ShowAsync<MudDialogProvider>([]);
        await screen.RunAsync(() => screen.Service<IDialogService>().ShowAsync<ReceiptLineDialog>("Satır", new DialogParameters { ["Receipt"] = receipt, ["Line"] = line }));

        await screen.TypeAsync("Alış fiyatı", "1.2.3");
        await screen.ClickAsync("Kaydet");
        Assert.Empty(saved);

        await screen.TypeAsync("Alış fiyatı", string.Empty);
        await screen.ClickAsync("Kaydet");
        Assert.Equal((null, true), (Assert.Single(saved).UnitPrice, saved[0].ClearPrice)); // emptied, not left as it was
    }

    /// <summary>A price emptied empties its lot (one price per product and lot): the box says so, with the lines it takes along.</summary>
    [Theory]
    [InlineData("L-1", null, "3. satır")]
    [InlineData("L-1", " l-1 ", "3. satır")]
    [InlineData("L-1", "L-2", null)] // it leaves its lot: only its own price goes
    [InlineData(null, null, "4., 5. satır")]
    [InlineData("L-3", null, null)] // alone in its lot
    public async Task Emptying_a_receipt_line_s_price_names_the_lines_that_lose_theirs_too(string? lot, string? retyped, string? lines)
    {
        var form = new ProductStockForm(Guid.NewGuid(), "RLM-1", "6204", true, Guid.NewGuid(), "Adet", false, [], false, true);
        await using var screen = ComponentRenderer.CreateFor([], services =>
        {
            services.AddSingleton(Fake.Of<IReceiptsClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<IStockOperationsClient>((_, _) => Task.FromResult<object>(ApiResult<ProductStockForm>.Success(form))));
            services.AddSingleton(Fake.Of<ICatalogClient>((name, _) => throw new NotSupportedException(name)));
        });
        var (product, other) = (form.ProductId, Guid.NewGuid());
        ReceiptLineDetail Line(int no, Guid of, string? itsLot, decimal? price) =>
            new(Guid.NewGuid(), no, of, "RLM-1", "6204", "Adet", false, null, null, itsLot, 10, null, null, "v") { UnitPrice = price, Currency = price is null ? null : "TRY" };
        var line = Line(1, product, lot, 90);
        var receipt = new ReceiptDetail(
            Guid.NewGuid(), "MK-000001", Guid.NewGuid(), "DEPO", Guid.NewGuid(), "Tedarikçi", null, new DateOnly(2026, 12, 1), null, ReceiptStatus.AwaitingControl, "Kontrol bekliyor",
            null, null, null, null, null, null, DateTimeOffset.UnixEpoch, null, "v", true, false, ShowsPrice: true,
            [line, Line(2, other, lot, 90), Line(3, product, "L-1", 90), Line(4, product, null, 90), Line(5, product, null, 90)], []);
        var root = await screen.ShowAsync<MudDialogProvider>([]);
        await screen.RunAsync(() => screen.Service<IDialogService>().ShowAsync<ReceiptLineDialog>("Satır", new DialogParameters { ["Receipt"] = receipt, ["Line"] = line }));
        Assert.Contains("Boş bırakılabilir; sonra parti fiyatından girilir", await screen.HtmlAsync(root));
        if (retyped is not null)
        {
            await screen.TypeAsync("Lot no", retyped);
        }

        await screen.KeyAsync("Alış fiyatı", string.Empty);

        var html = await screen.HtmlAsync(root);
        if (lines is null)
        {
            Assert.DoesNotContain("fiyat boşalır", html);
        }
        else
        {
            Assert.Contains($"Kaydedince aynı ürün ve lotun öbür satırlarında da fiyat boşalır ({lines}).", html);
        }
    }

    /// <summary>A filter: without the size nobody could read, the list would answer another question.</summary>
    [Fact]
    public async Task A_filter_with_an_unread_size_shows_no_list_and_another_measure_starts_empty()
    {
        var (category, bore, outer) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        List<decimal?> asked = [];
        List<string?> files = [];
        await using var screen = ComponentRenderer.CreateFor([CatalogPermissions.ProductsView, CatalogPermissions.ProductsExport], services =>
        {
            services.AddCascadingValue(_ => Breakpoint.Lg); // a file is a computer's work: a phone shows no button for it
            services.AddSingleton(Fake.Of<IExcelClient>((_, args) =>
            {
                files.Add((string?)args[1]);
                return Task.FromResult<object>(ApiResult<ExcelFile>.Failed(["Dosya yok."]));
            }));
            services.AddSingleton(DispatchProxy.Create<IFileDownloader, FieldMessageTests.NoCalls>());
            services.AddSingleton(Fake.Of<ICatalogClient>((name, args) => Task.FromResult<object>(name switch
            {
                nameof(ICatalogClient.GetCategoriesAsync) => ApiResult<IReadOnlyList<CategorySummary>>.Success([Category(category, [bore, outer])]),
                nameof(ICatalogClient.SearchBaseCodesAsync) => Search((decimal?)args[3]),
                _ => throw new NotSupportedException(name),
            })));
        });
        object Search(decimal? min)
        {
            asked.Add(min);
            return ApiResult<IReadOnlyList<BaseCodeSummary>>.Success([]);
        }

        var root = await screen.ShowAsync<BaseCodesPage>([]);
        await screen.RunAsync(() => Select("Kategori").ValueChanged.InvokeAsync(category));
        await screen.RunAsync(() => Select("Ölçü").ValueChanged.InvokeAsync(bore));
        await screen.TypeAsync("En az", "20");
        Assert.Equal(20m, asked[^1]);
        var before = asked.Count;

        await screen.TypeAsync("En az", "20mm");
        Assert.Equal(before, asked.Count);
        Assert.Contains($"Ölçü: {TypedNumber.NotANumberMessage}", await screen.HtmlAsync(root), StringComparison.Ordinal);

        // S-5: nor would the file; with the size read again it is made for it.
        await screen.ClickAsync("Excel'e aktar");
        Assert.Empty(files);
        await screen.TypeAsync("En az", "20");
        await screen.ClickAsync("Excel'e aktar");
        Assert.Contains("min=20", Assert.Single(files), StringComparison.Ordinal);
        await screen.TypeAsync("En az", "20mm");
        before = asked.Count;

        await screen.RunAsync(() => Select("Ölçü").ValueChanged.InvokeAsync(outer));
        var html = await screen.HtmlAsync(root);
        Assert.Equal((before + 1, (decimal?)null), (asked.Count, asked[^1]));
        Assert.DoesNotContain("20mm", html, StringComparison.Ordinal);
        Assert.DoesNotContain(TypedNumber.NotANumberMessage, html, StringComparison.Ordinal);

        await screen.TypeAsync("En az", "x");
        Assert.Contains(TypedNumber.NotANumberMessage, await screen.HtmlAsync(root), StringComparison.Ordinal);
        await screen.TypeAsync("En az", string.Empty);
        Assert.Equal(before + 2, asked.Count);
        Assert.DoesNotContain(TypedNumber.NotANumberMessage, await screen.HtmlAsync(root), StringComparison.Ordinal);

        MudSelect<Guid?> Select(string label) => screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == label);
    }

    /// <summary>
    /// A page whose cards or forms are sent one by one asks for the pressed one's boxes alone (T2-09): the boxes must then say which one
    /// they are in, or nothing would stop.
    /// </summary>
    [Fact]
    public void A_page_that_asks_for_one_card_tells_its_boxes_which_card_they_are_in()
    {
        var byCard = RepoFiles.UiPages().Where(f => OfOneCard().IsMatch(File.ReadAllText(f))).ToList();

        Assert.Equal(["DamagedPage.razor", "GeneralRatesPage.razor", "PutBackPage.razor"], byCard.Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.All(byCard, f =>
        {
            var text = File.ReadAllText(f);
            Assert.All(OfOneCard().Matches(text), m => Assert.Contains($"<CascadingValue Name=\"@UnreadNumbers.Part\" Value=\"{m.Groups["part"].Value}\"", text, StringComparison.Ordinal));
        });
    }

    [GeneratedRegex(@"Unread\.StopAsync\([^(),]+, (?<part>\w+)")]
    private static partial Regex OfOneCard();

    private static bool IsTransferStep(string text) => text.Contains("@inherits TransferStepDialog<", StringComparison.Ordinal) || text.Contains("@inherits OnTheWayDialog<", StringComparison.Ordinal);

    private static CategorySummary Category(Guid id, Guid[] sizes) => new(id, null, "Rulman", "RLM", false, 12, EquivalenceMode.Automatic,
        [.. sizes.Select((s, i) => new AttributeDefinitionInfo(s, $"Ölçü {i + 1}", "mm", AttributeValueType.Number, true, true))]);

    [GeneratedRegex("^(Get|List|Search|Preview|Parse|Resolve|Suggest|Templates|TemplateFile|ErrorReport|Export|Login)")]
    private static partial Regex Reads();

    [GeneratedRegex("<(NumberBox|QuantityField|LinePriceFields|PutBackFields|DayBox|BinPicker(?! IsFilter))\\b")]
    private static partial Regex Boxes();

    [GeneratedRegex(@"(?m)^    (?=(?:private|protected|public|internal) [^=;]*\([^\n]*\)\s*(?:=>|$))")]
    private static partial Regex Methods();
}

using System.Reflection;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Auth;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Orders;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// A number box keeps the message the form gave it when the user leaves it (T2-03 polish round, P-1): the control validates
/// itself on every key and on blur and would drop it. The components are drawn for real, without a browser.
/// </summary>
public sealed partial class FieldMessageTests
{
    [Fact]
    public async Task An_emptied_quantity_of_an_order_keeps_its_message_after_leaving_the_box()
    {
        var line = new OrderLine(Guid.NewGuid(), "R-1", "6204 ZZ", Guid.NewGuid(), "Adet", 0, 0, 0, 0, null, null) { Quantity = 8, Waiting = 8 };
        var order = new OrderDetail(
            new OrderListItem(Guid.NewGuid(), "MS-000001", CustomerOrderType.Order, DocumentKind.CustomerOrder, Guid.NewGuid(), "M", Guid.NewGuid(), "C", "Cari",
                DateTimeOffset.UnixEpoch, null, false, true, 1, null) { Version = [1] }, [line]);
        var user = new ClaimsPrincipal(new ClaimsIdentity([new(UserClaims.Permission, InventoryPermissions.ReservationsCreate), new(UserClaims.Permission, InventoryPermissions.ReservationsCancel)], "test"));
        await using var screen = ComponentRenderer.Create(services =>
        {
            services.AddSingleton(DispatchProxy.Create<IOrdersClient, NoCalls>());
            services.AddCascadingValue(_ => Task.FromResult(new AuthenticationState(user)));
        });
        var root = await screen.ShowAsync<MudDialogProvider>([]);
        await screen.RunAsync(() => screen.Service<IDialogService>().ShowAsync<OrderQuantitiesDialog>("Miktarlar",
            new DialogParameters<OrderQuantitiesDialog> { { d => d.Order, order } }));

        await screen.SendAsync("onfocus", new FocusEventArgs());
        await screen.SendAsync("oninput", new ChangeEventArgs { Value = string.Empty });
        Assert.Contains(OrderQuantityRow.EmptyMessage, await screen.HtmlAsync(root));

        await screen.SendAsync("onblur", new FocusEventArgs());
        Assert.Contains(OrderQuantityRow.EmptyMessage, await screen.HtmlAsync(root));

        await screen.SendAsync("oninput", new ChangeEventArgs { Value = "5" });
        await screen.SendAsync("onblur", new FocusEventArgs());
        Assert.DoesNotContain(OrderQuantityRow.EmptyMessage, await screen.HtmlAsync(root));
    }

    [Fact]
    public async Task A_message_of_the_server_under_a_quantity_stays_after_leaving_the_box()
    {
        await using var screen = ComponentRenderer.Create();
        var root = await screen.ShowAsync<QuantityField>(new() { [nameof(QuantityField.Quantity)] = 3m, [nameof(QuantityField.Error)] = "Stok yetmiyor." });

        await screen.SendAsync("onfocus", new FocusEventArgs());
        await screen.SendAsync("onblur", new FocusEventArgs());

        Assert.Contains("Stok yetmiyor.", await screen.HtmlAsync(root));
    }

    [Fact]
    public async Task A_message_of_the_server_under_a_sale_price_stays_after_leaving_the_box()
    {
        await using var screen = ComponentRenderer.Create();
        var refused = new ApiResult { Errors = ["Fiyat eksi olamaz."], Fields = new Dictionary<string, IReadOnlyList<string>> { ["lines[0].unitPrice"] = ["Fiyat eksi olamaz."] } };
        var root = await screen.ShowAsync<LinePriceFields>(new() { [nameof(LinePriceFields.Line)] = new OperationLineModel { UnitPrice = 3 }, [nameof(LinePriceFields.Failure)] = refused });

        await screen.SendAsync("onfocus", new FocusEventArgs());
        await screen.SendAsync("onblur", new FocusEventArgs());

        Assert.Contains("Fiyat eksi olamaz.", await screen.HtmlAsync(root));
    }

    /// <summary>The boxes of the older screens as well (T2-04, step 12): a number box that shows a message of the form keeps it.</summary>
    [Fact]
    public void Every_number_box_with_a_message_of_the_form_keeps_it()
    {
        var dropping = Directory.EnumerateFiles(RepoFiles.WebUi, "*.razor", SearchOption.AllDirectories)
            .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(p => p is "bin" or "obj"))
            .SelectMany(f => NumberBox().Matches(File.ReadAllText(f)).Select(m => (File: Path.GetFileName(f), Box: m.Value)))
            .Where(b => b.Box.Contains("ErrorText=", StringComparison.Ordinal) && !b.Box.Contains("FieldMessage.Keep(", StringComparison.Ordinal))
            .Select(b => $"{b.File}: {b.Box.Split('\n')[0].Trim()}");

        Assert.Empty(dropping);
    }

    /// <summary>
    /// The iPhone's whole-number keypad has no comma. MudBlazor asks for the decimal one by itself when the box takes decimals
    /// (T2-04, P-6), so no such box may name another; <c>QuantityField</c> decides by the unit.
    /// </summary>
    [Fact]
    public async Task Every_number_box_that_takes_decimals_asks_for_a_keypad_with_a_comma()
    {
        await using var screen = ComponentRenderer.CreateFor([], _ => { });
        Assert.Contains("inputmode=\"decimal\"", await screen.HtmlAsync(await screen.ShowAsync<NumberBox>([])), StringComparison.Ordinal);
        Assert.Contains("inputmode=\"decimal\"", await screen.HtmlAsync(await screen.ShowAsync<MudNumericField<double>>([])), StringComparison.Ordinal);

        var boxes = Directory.EnumerateFiles(RepoFiles.WebUi, "*.razor", SearchOption.AllDirectories)
            .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(p => p is "bin" or "obj") && Path.GetFileName(f) != "QuantityField.razor")
            .SelectMany(f => NumberBox().Matches(File.ReadAllText(f)).Select(m => (File: Path.GetFileName(f), Box: m.Value)))
            .Where(b => DecimalBox().IsMatch(b.Box))
            .ToList();

        Assert.NotEmpty(boxes);
        Assert.Empty(boxes.Where(b => b.Box.Contains("inputmode", StringComparison.OrdinalIgnoreCase)).Select(b => $"{b.File}: {b.Box.Split('\n')[0].Trim()}"));
    }

    /// <summary>What reaches the phone, not what the page says: a whole-number unit has no comma key, the others have one.</summary>
    [Theory]
    [InlineData(false, "numeric")]
    [InlineData(true, "decimal")]
    public async Task The_quantity_box_asks_for_the_keypad_of_its_unit(bool fraction, string keypad)
    {
        await using var screen = ComponentRenderer.CreateFor([], _ => { });
        var form = new ProductStockForm(Guid.NewGuid(), "RLM-1", "6205", true, Guid.NewGuid(), "Adet", fraction, [], false, false);

        foreach (var parameters in new Dictionary<string, object?>[] { new() { ["Form"] = form }, new() { ["AllowsFraction"] = fraction } })
        {
            var html = await screen.HtmlAsync(await screen.ShowAsync<QuantityField>(parameters));
            Assert.Equal(keypad, Assert.Single(InputModes().Matches(html)).Groups[1].Value);
        }
    }

    /// <summary>On a phone a cell with a name, a brand and a code wraps beside its label instead of being pushed out.</summary>
    [Theory]
    [InlineData("MovementHistoryPage.razor")]
    [InlineData("BinContentsReportPage.razor")]
    public void The_product_cells_of_the_long_lists_wrap_on_a_phone(string page)
    {
        var file = Assert.Single(Directory.EnumerateFiles(Path.Combine(RepoFiles.WebUi, "Pages"), page, SearchOption.AllDirectories));

        Assert.All(File.ReadLines(file).Where(l => l.Contains("<MudTd DataLabel=\"Ürün\">", StringComparison.Ordinal)).ToList() is { Count: > 0 } cells ? cells : [string.Empty],
            cell => Assert.Contains("<div class=\"cell-value\">", cell, StringComparison.Ordinal));
    }

    /// <summary>
    /// A day needs 81 px beside its two buttons. It has them on a line of its own on a phone, in a third of the page up to 1280 px
    /// (a quarter beside the menu leaves 65 px at 1024 px) and in a quarter from there on (a sixth leaves 62 px at 1366 px).
    /// </summary>
    [Theory]
    [InlineData("MovementHistoryPage.razor")]
    [InlineData("CountDifferencesPage.razor")]
    [InlineData("MissingPage.razor")]
    [InlineData("DeliveryNotesPage.razor")]
    [InlineData("ReceiptsPage.razor")]
    [InlineData("DiscrepanciesPage.razor")]
    [InlineData("StockStatusPage.razor")]
    [InlineData("ReportPeriod.razor")]
    [InlineData("NewOrderPage.razor", 1)]
    public void Each_day_of_a_list_s_filter_shows_its_whole_year(string page, int days = 2)
    {
        var file = Assert.Single(Directory.EnumerateFiles(RepoFiles.WebUi, page, SearchOption.AllDirectories));

        Assert.Equal(Enumerable.Repeat("xs=\"12\" sm=\"4\" lg=\"3\"", days), DayInGrid().Matches(File.ReadAllText(file)).Select(m => m.Groups[1].Value));
    }

    /// <summary>
    /// The hints "Ürün (isteğe bağlı)" and "AA01 ya da alan" need half a row until the page is 1280 px wide: beside the menu
    /// a window of 1024 px has some 740 px for the row, and a quarter of it (md 3) cuts them.
    /// </summary>
    [Fact]
    public void The_product_and_shelf_filters_have_room_for_their_hint()
    {
        var pages = RepoFiles.UiPages().Select(f => (Page: Path.GetFileName(f), Text: File.ReadAllText(f))).ToList();
        var products = pages.SelectMany(p => ProductFilterInGrid().Matches(p.Text).Select(m => (p.Page, Sizes: m.Groups[1].Value))).ToList();
        var shelves = pages.SelectMany(p => ShelfFilterInGrid().Matches(p.Text).Select(m => (p.Page, Sizes: m.Groups[1].Value))).ToList();

        Assert.Equal(pages.Sum(p => p.Text.Split("Placeholder=\"Ürün (isteğe bağlı)\"").Length - 1), products.Count);
        Assert.Equal(pages.Sum(p => p.Text.Split("IsFilter=\"true\"").Length - 1), shelves.Count);
        Assert.All(products, p => Assert.Matches("^xs=\"12\" sm=\"[68]\"( md=\"4\"| lg=\"3\")$", p.Sizes));
        Assert.All(shelves, p => Assert.Matches("^xs=\"12\" sm=\"6\"( lg=\"4\")?$", p.Sizes));
    }

    /// <summary>The entry date of a stock entry's line stands in a paper of its own: a third of the row at 1024 px, as the days of the filters.</summary>
    [Fact]
    public void The_entry_date_of_a_line_shows_its_whole_year()
    {
        var page = File.ReadAllText(Assert.Single(Directory.EnumerateFiles(RepoFiles.WebUi, "StockEntryPage.razor", SearchOption.AllDirectories)));

        Assert.Equal("xs=\"12\" sm=\"6\" md=\"4\" lg=\"3\"", Assert.Single(DayInGrid().Matches(page)).Groups[1].Value);
    }

    /// <summary>
    /// The shelf box of a stock form has two buttons beside the code: a quarter of the row left 36 px for it at 1024 px, less than
    /// "AA01" needs. It has half a row until the page is 1280 px wide.
    /// </summary>
    [Theory]
    [InlineData("StockEntryPage.razor", 1)]
    [InlineData("StockMovePage.razor", 2)]
    [InlineData("ConditionChangePage.razor", 1)]
    [InlineData("DamagedPage.razor", 1)]
    public void The_shelf_box_of_a_stock_form_has_room_for_a_code(string page, int boxes)
    {
        var text = File.ReadAllText(Assert.Single(Directory.EnumerateFiles(RepoFiles.WebUi, page, SearchOption.AllDirectories)));

        var sizes = ShelfInGrid().Matches(text).Select(m => m.Groups[1].Value).Where(s => s.Contains("md=")).ToList();

        Assert.Equal(Enumerable.Repeat("xs=\"12\" sm=\"6\" md=\"6\" lg=\"3\"", boxes), sizes);
    }

    [GeneratedRegex("<MudItem ([^>]*)>\\s*<BinPicker ")]
    private static partial Regex ShelfInGrid();

    [GeneratedRegex("<MudItem ([^>]*)>\\s*<ProductPicker [^>]*Placeholder=\"Ürün \\(isteğe bağlı\\)\"")]
    private static partial Regex ProductFilterInGrid();

    [GeneratedRegex("<MudItem ([^>]*)>(?:\\s*@if [^\\r\\n]*\\s*\\{)?\\s*<BinPicker IsFilter=\"true\"")]
    private static partial Regex ShelfFilterInGrid();

    [GeneratedRegex("<MudItem ([^>]*)>\\s*<(?:MudDatePicker|DayBox)")]
    private static partial Regex DayInGrid();

    [GeneratedRegex("<(MudNumericField|NumberBox).*?/>", RegexOptions.Singleline)]
    private static partial Regex NumberBox();

    [GeneratedRegex("<NumberBox|\\bT=\"(decimal|double)\\??\"")]
    private static partial Regex DecimalBox();

    [GeneratedRegex("inputmode=\"([a-z]+)\"")]
    private static partial Regex InputModes();

    public class NoCalls : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => throw new NotSupportedException(targetMethod?.Name);
    }
}

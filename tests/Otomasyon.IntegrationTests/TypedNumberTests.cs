using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using MudBlazor;
using Otomasyon.Web.Ui.Operations;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// T2-06, P-16: how a typed number is read. "1.5" was read as 15 and went into stock that way; what was read right before is
/// still read the same.
/// </summary>
public sealed partial class TypedNumberTests
{
    /// <summary>What the boxes read right before the rule for the dot; the values were taken from the library's own reading.</summary>
    [Theory]
    [InlineData("1", "1")]
    [InlineData("007", "7")]
    [InlineData("1500", "1500")]
    [InlineData("1.500", "1500")]
    [InlineData("12.000", "12000")]
    [InlineData("1.500,5", "1500.5")]
    [InlineData("1.234.567", "1234567")]
    [InlineData("1.234.567,25", "1234567.25")]
    [InlineData("1,5", "1.5")]
    [InlineData("0,5", "0.5")]
    [InlineData("1500,25", "1500.25")]
    [InlineData("1,500", "1.5")]
    [InlineData(",5", "0.5")]
    [InlineData("5,", "5")]
    [InlineData("5.", "5")]
    [InlineData("1.500.", "1500")]
    [InlineData("1.500,", "1500")]
    [InlineData(" 7 ", "7")]
    [InlineData("-3,5", "-3.5")]
    [InlineData("-1.500", "-1500")]
    [InlineData("+3", "3")]
    public void What_was_read_right_is_read_the_same(string text, string expected) => Assert.Equal(expected, Read(text));

    [Theory]
    [InlineData("1.5", "1.5")]
    [InlineData("12.75", "12.75")]
    [InlineData("0.5", "0.5")]
    [InlineData(".5", "0.5")]
    [InlineData("1.50", "1.5")]
    [InlineData("1500.5", "1500.5")]
    [InlineData("1.2345", "1.2345")]
    [InlineData("-3.5", "-3.5")]
    public void A_dot_that_cannot_separate_thousands_is_the_decimal_separator(string text, string expected) => Assert.Equal(expected, Read(text));

    /// <summary>Three digits follow the dot, but nobody writes a thousands group after a zero or after four digits.</summary>
    [Theory]
    [InlineData("0.500", "0.5")]
    [InlineData("0.125", "0.125")]
    [InlineData("1234.567", "1234.567")]
    public void Three_digits_after_a_figure_that_has_no_thousands_group_are_decimals(string text, string expected) => Assert.Equal(expected, Read(text));

    /// <summary>Some of these gave a number before (1.2.3 was 123): none says which one was meant.</summary>
    [Theory]
    [InlineData("1.2.3")]
    [InlineData("1.5,5")]
    [InlineData("1.50.000")]
    [InlineData("1,234.5")]
    [InlineData("1,2,3")]
    [InlineData("1 500")]
    [InlineData("1.5x")]
    [InlineData("abc")]
    [InlineData("-")]
    [InlineData(".")]
    [InlineData(",")]
    [InlineData(" ")]
    [InlineData("1500000000000000000000000000000")]
    public void What_is_no_number_is_not_guessed(string text) => Assert.Null(Read(text));

    private static string? Read(string text) => TypedNumber.TryRead(text, out var value) ? value.ToString("0.#######", CultureInfo.InvariantCulture) : null;

    /// <summary>
    /// The box tells its page at every key, so half a number has a value too ("1.5" on the way to "1.500"). It must not be
    /// written back while it is typed: the next key would make "1,500" of it, one and a half.
    /// </summary>
    [Theory]
    [InlineData("1.500", 1500, "1500")]
    [InlineData("1.500,5", 1500.5, "1500,5")]
    [InlineData("1.234.567", 1234567, "1234567")]
    [InlineData("1.5", 1.5, "1,5")]
    [InlineData("12.75", 12.75, "12,75")]
    [InlineData("1,50", 1.5, "1,5")]
    [InlineData("0.500", 0.5, "0,5")]
    public async Task A_number_typed_key_by_key_stays_as_typed_and_is_shown_as_it_was_read_when_the_box_is_left(string typed, double value, string left)
    {
        await using var screen = ComponentRenderer.Create();
        var root = await screen.ShowAsync<Page>([]);
        var page = screen.Root<Page>();

        var box = string.Empty;
        foreach (var key in typed)
        {
            await screen.KeyAsync("Miktar", box + key);
            box = BoxOf(await screen.HtmlAsync(root));
        }

        Assert.Equal((typed, (decimal?)value), (box, page.Quantity));
        await screen.LeaveBoxAsync("Miktar");
        Assert.Equal((left, (decimal?)value), (BoxOf(await screen.HtmlAsync(root)), page.Quantity));
    }

    [Fact]
    public async Task What_the_page_puts_into_the_box_replaces_what_was_typed()
    {
        await using var screen = ComponentRenderer.Create();
        var root = await screen.ShowAsync<Page>([]);
        await screen.KeyAsync("Miktar", "1.5");

        await screen.RunAsync(() => screen.Root<Page>().SetAsync(4));
        Assert.Equal("4", BoxOf(await screen.HtmlAsync(root)));
        await screen.KeyAsync("Miktar", "1.5");
        await screen.RunAsync(() => screen.Root<Page>().SetAsync(null));
        Assert.Equal(string.Empty, BoxOf(await screen.HtmlAsync(root)));
    }

    [Fact]
    public async Task A_text_that_is_no_number_leaves_no_quantity_and_says_so_in_Turkish()
    {
        await using var screen = ComponentRenderer.Create();
        var root = await screen.ShowAsync<Page>([]);
        await screen.KeyAsync("Miktar", "1.5");

        await screen.KeyAsync("Miktar", "1.5.2");

        Assert.Null(screen.Root<Page>().Quantity);
        Assert.Contains(TypedNumber.NotANumberMessage, await screen.HtmlAsync(root), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_format_of_a_box_is_kept()
    {
        await using var screen = ComponentRenderer.Create();

        var html = await screen.HtmlAsync(await screen.ShowAsync<NumberBox>(new() { ["Value"] = 2.500m, ["Format"] = OperationTexts.QuantityFormat }));

        Assert.Equal("2,5", BoxOf(html));
    }

    /// <summary>Quantities, prices, rates and sizes: a new decimal box that is not the shared one would read "1.5" as 15 again.</summary>
    [Fact]
    public void Every_decimal_box_is_the_shared_one()
    {
        var own = Directory.EnumerateFiles(RepoFiles.WebUi, "*.razor", SearchOption.AllDirectories)
            .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(p => p is "bin" or "obj"))
            .Where(f => DecimalBox().IsMatch(File.ReadAllText(f)))
            .Select(Path.GetFileName);

        Assert.Empty(own);
    }

    private static string BoxOf(string html) => BoxValue().Match(html).Groups[1].Value;

    [GeneratedRegex(" value=\"([^\"]*)\"")]
    private static partial Regex BoxValue();

    [GeneratedRegex("""<MudNumericField\b[^>]*\bT="decimal\??"[^>]*>""")]
    private static partial Regex DecimalBox();

    /// <summary>A page that keeps what its box says and draws itself again, as every page does.</summary>
    private sealed class Page : ComponentBase
    {
        public decimal? Quantity { get; private set; }

        public Task SetAsync(decimal? value)
        {
            Quantity = value;
            StateHasChanged();
            return Task.CompletedTask;
        }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<QuantityField>(0);
            builder.AddComponentParameter(1, nameof(QuantityField.Quantity), Quantity);
            builder.AddComponentParameter(2, nameof(QuantityField.QuantityChanged), EventCallback.Factory.Create<decimal?>(this, q => Quantity = q));
            builder.CloseComponent();
        }
    }
}

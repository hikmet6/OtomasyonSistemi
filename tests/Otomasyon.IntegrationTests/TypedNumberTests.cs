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

    [Theory]
    [InlineData("₺12,5", 12.5)]
    [InlineData("12,5 TL", 12.5)]
    [InlineData("12,5TL", 12.5)]
    [InlineData(" ₺ 1.500,50 ", 1500.5)]
    [InlineData("7 tl", 7)]
    [InlineData("-3,5 ₺", -3.5)]
    public void The_sign_of_the_lira_and_the_spaces_around_a_number_are_read_away(string text, double expected) =>
        Assert.Equal(expected.ToString(CultureInfo.InvariantCulture), Read(text));

    /// <summary>The currency of a price is chosen beside it: a "$" read away here would be saved as lira.</summary>
    [Theory]
    [InlineData("$12,5")]
    [InlineData("12 USD")]
    [InlineData("€5")]
    [InlineData("₺")]
    [InlineData("TL")]
    [InlineData("₺12 TL")]
    public void The_sign_of_another_currency_is_not_read_away(string text) => Assert.Null(Read(text));

    /// <summary>
    /// T2-06, A-1: the text stays with its message when the box is left, and the page's own save is stopped. A price box tells
    /// its page only when it is left, which is the same click as "Kaydet".
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_text_that_is_no_number_stays_in_the_box_and_stops_what_the_page_would_save(bool immediate)
    {
        await using var screen = ComponentRenderer.Create();
        var root = await screen.ShowAsync<Page>(new() { ["Immediate"] = immediate });
        var page = screen.Root<Page>();
        var unread = screen.Service<UnreadNumbers>();
        await screen.TypeAsync("Miktar", "7");
        Assert.Equal((7m, false), (page.Quantity, await unread.StopAsync(null)));

        await screen.TypeAsync("Miktar", "7,5x");

        var html = await screen.HtmlAsync(root);
        Assert.Equal("7,5x", BoxOf(html));
        Assert.Contains(TypedNumber.NotANumberMessage, html, StringComparison.Ordinal);
        Assert.Null(page.Quantity);
        Assert.True(await unread.StopAsync(null));

        await screen.TypeAsync("Miktar", "7,5");
        html = await screen.HtmlAsync(root);
        Assert.Equal(("7,5", 7.5m, false), (BoxOf(html), page.Quantity, await unread.StopAsync(null)));
        Assert.DoesNotContain(TypedNumber.NotANumberMessage, html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_box_taken_off_the_page_or_switched_off_stops_nothing()
    {
        await using var screen = ComponentRenderer.Create();
        await screen.ShowAsync<Page>([]);
        var page = screen.Root<Page>();
        var unread = screen.Service<UnreadNumbers>();
        await screen.TypeAsync("Miktar", "x");
        Assert.True(unread.Any(null));

        await screen.RunAsync(() => page.ShowAsync(disabled: true));
        Assert.False(unread.Any(null));
        await screen.RunAsync(() => page.ShowAsync());
        Assert.True(unread.Any(null));
        await screen.RunAsync(() => page.ShowAsync(hidden: true));
        Assert.False(unread.Any(null));
    }

    /// <summary>A-2: "Hepsi geldi" puts a number into the box, a new form has a new box; what was typed goes, and its message.</summary>
    [Theory]
    [InlineData(4, "4")]
    [InlineData(null, "")]
    public async Task What_the_page_puts_into_the_box_takes_the_message_of_the_old_text_with_it(int? value, string shown)
    {
        await using var screen = ComponentRenderer.Create();
        var root = await screen.ShowAsync<Page>([]);
        var unread = screen.Service<UnreadNumbers>();
        await screen.TypeAsync("Miktar", "7,5x");

        await screen.RunAsync(() => value is null ? screen.Root<Page>().NewFormAsync() : screen.Root<Page>().SetAsync(value));

        var html = await screen.HtmlAsync(root);
        Assert.Equal(shown, BoxOf(html));
        Assert.DoesNotContain(TypedNumber.NotANumberMessage, html, StringComparison.Ordinal);
        Assert.False(unread.Any(null));

        await screen.LeaveBoxAsync("Miktar");
        html = await screen.HtmlAsync(root);
        Assert.Equal((shown, value), (BoxOf(html), (int?)screen.Root<Page>().Quantity));
        Assert.DoesNotContain(TypedNumber.NotANumberMessage, html, StringComparison.Ordinal);
    }

    /// <summary>A page drawn again for another reason has said nothing about the box.</summary>
    [Fact]
    public async Task A_page_drawn_again_leaves_the_text_that_is_no_number()
    {
        await using var screen = ComponentRenderer.Create();
        var root = await screen.ShowAsync<Page>([]);
        await screen.TypeAsync("Miktar", "7,5x");

        await screen.RunAsync(() => screen.Root<Page>().ShowAsync());

        var html = await screen.HtmlAsync(root);
        Assert.Equal("7,5x", BoxOf(html));
        Assert.Contains(TypedNumber.NotANumberMessage, html, StringComparison.Ordinal);
    }

    /// <summary>A filter searches again when its box changes, and also when a text that gave no value becomes readable.</summary>
    [Fact]
    public async Task A_page_hears_of_a_text_that_becomes_unreadable_or_empty_without_a_new_value()
    {
        await using var screen = ComponentRenderer.Create();
        await screen.ShowAsync<Page>(new() { ["Immediate"] = false });
        var page = screen.Root<Page>();

        await screen.TypeAsync("Miktar", "abc");
        Assert.Equal((0, 1), (page.Told, page.Heard));
        await screen.TypeAsync("Miktar", string.Empty);
        Assert.Equal((0, 2), (page.Told, page.Heard));
        await screen.TypeAsync("Miktar", "5");
        Assert.Equal((1, 2), (page.Told, page.Heard));
        await screen.TypeAsync("Miktar", "5x");
        Assert.Equal((2, 2), (page.Told, page.Heard));
    }

    /// <summary>A-4: nobody writes a rate or a size with a thousands dot; with two of them there is no other reading.</summary>
    [Theory]
    [InlineData("48.125", 48.125)]
    [InlineData("12.700", 12.7)]
    [InlineData("99.1", 99.1)]
    [InlineData("48,125", 48.125)]
    [InlineData("1.234,5", 1234.5)]
    [InlineData("1.234.567", 1234567)]
    public async Task In_a_rate_or_a_size_a_single_dot_is_the_decimal_separator(string text, double expected)
    {
        await using var screen = ComponentRenderer.Create();
        await screen.ShowAsync<Page>(new() { ["Immediate"] = false, ["DotIsDecimal"] = true });

        await screen.TypeAsync("Miktar", text);

        Assert.Equal((decimal)expected, screen.Root<Page>().Quantity);
    }

    /// <summary>
    /// Every box that is labelled as a rate or a percent or measured in millimetres reads its dot that way. "En az" and "En çok" are the two ends of a
    /// size only when they are the whole label: "En az kaç gündür stokta" asks for whole days, and its dot groups thousands.
    /// </summary>
    [Fact]
    public void Every_rate_and_size_box_takes_the_dot_as_the_decimal_separator()
    {
        var sizes = Boxes().Where(b => SizeOrRate().IsMatch(b.Box)).ToList();

        Assert.True(sizes.Count >= 30, $"{sizes.Count} rate and size boxes were found.");
        Assert.Empty(sizes.Where(b => !b.Box.Contains("DotIsDecimal=\"true\"", StringComparison.Ordinal)).Select(b => $"{b.File}: {b.Box.Split('\n')[0].Trim()}"));
        Assert.Empty(Boxes().Except(sizes).Where(b => b.Box.Contains("DotIsDecimal=\"true\"", StringComparison.Ordinal)).Select(b => $"{b.File}: {b.Box.Split('\n')[0].Trim()}"));
    }

    private static IEnumerable<(string File, string Box)> Boxes() => RepoFiles.UiPages()
        .SelectMany(f => NumberBoxes().Matches(File.ReadAllText(f)).Select(m => (Path.GetFileName(f), m.Value)));

    [GeneratedRegex("<NumberBox.*?/>", RegexOptions.Singleline)]
    private static partial Regex NumberBoxes();

    [GeneratedRegex("Label=\"(Kur|@\\(\\$\"[^\"]*(Kur|kuru)|[^\"]* kuru \\(bilgi\\)|[^\"]* %\"|[^\"]*\\(mm\\)|İç çap|Dış çap|Genişlik B|Etiket genişliği|Etiket yüksekliği|Sol boşluk|Üst boşluk|Sütun aralığı|Satır aralığı|@Label\\(attribute\\)|En az\"|En çok\")")]
    private static partial Regex SizeOrRate();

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
        var own = RepoFiles.UiPages()
            .Where(f => DecimalBox().IsMatch(File.ReadAllText(f)))
            .Select(Path.GetFileName);

        Assert.Empty(own);
    }

    private static string BoxOf(string html) => BoxValue().Match(html).Groups[1].Value;

    [GeneratedRegex(" value=\"([^\"]*)\"")]
    private static partial Regex BoxValue();

    [GeneratedRegex("""<MudNumericField\b[^>]*\bT="(decimal|double|float)\??"[^>]*>""")]
    private static partial Regex DecimalBox();

    /// <summary>A page that keeps what its box says and draws itself again, as every page does.</summary>
    private sealed class Page : ComponentBase
    {
        private bool hidden;
        private bool disabled;
        private int turn;

        [Parameter]
        public bool Immediate { get; set; } = true;

        [Parameter]
        public bool DotIsDecimal { get; set; }

        public decimal? Quantity { get; private set; }

        public int Told { get; private set; }

        public int Heard { get; private set; }

        public Task ShowAsync(bool hidden = false, bool disabled = false)
        {
            (this.hidden, this.disabled) = (hidden, disabled);
            StateHasChanged();
            return Task.CompletedTask;
        }

        public Task NewFormAsync()
        {
            turn++;
            return SetAsync(null);
        }

        public Task SetAsync(decimal? value)
        {
            Quantity = value;
            StateHasChanged();
            return Task.CompletedTask;
        }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            if (hidden)
            {
                return;
            }

            if (Immediate)
            {
                builder.OpenComponent<QuantityField>(0);
                builder.SetKey(turn);
                builder.AddComponentParameter(1, nameof(QuantityField.Quantity), Quantity);
                builder.AddComponentParameter(2, nameof(QuantityField.QuantityChanged), EventCallback.Factory.Create<decimal?>(this, q => Quantity = q));
                builder.AddComponentParameter(3, nameof(QuantityField.Disabled), disabled);
                builder.CloseComponent();
            }
            else
            {
                builder.OpenComponent<NumberBox>(4);
                builder.AddComponentParameter(5, "Label", "Miktar");
                builder.AddComponentParameter(6, "Value", Quantity);
                builder.AddComponentParameter(7, "ValueChanged", EventCallback.Factory.Create<decimal?>(this, q => (Quantity, Told) = (q, Told + 1)));
                builder.AddComponentParameter(9, nameof(NumberBox.DotIsDecimal), DotIsDecimal);
                builder.AddComponentParameter(8, nameof(NumberBox.ReadabilityChanged), EventCallback.Factory.Create(this, () => Heard++));
                builder.CloseComponent();
            }
        }
    }
}

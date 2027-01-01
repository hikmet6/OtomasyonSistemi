using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Otomasyon.Desktop.Look;

namespace Otomasyon.Desktop.Tests.Look;

/// <summary>The card and the small window: what stands in them and where, and what a screen reader finds there.</summary>
public sealed class CardsTests
{
    private const string Title = "Onay bekliyor";
    private const string Text = "Bu bilgisayar kaydedildi ve bir yöneticinin onayını bekliyor. Web uygulamasında Cihazlar ekranından onaylanır.";

    public static TheoryData<bool> CardAndWindow => [true, false];

    public static MatrixTheoryData<bool, double> CardAndWindowAtEveryScale => new([true, false], [1, 1.25, 1.5, 1.75, 2]);

    /// <summary>Rows that lost their last button, each at some of these scales. Windows lets one choose 120 % too, where the gap between two buttons ends within a pixel.</summary>
    public static MatrixTheoryData<string, double> RowsAndScales => new(
        ["Kaydet|Kaydetmeden kapat|Vazgeç", "Hepsini kapat|Yalnız bunu kapat|Vazgeç", "Kaydet|Yeniden dene|Kaydet ve kapat"], [1, 1.2, 1.25, 1.5, 1.75, 2]);

    [Theory]
    [MemberData(nameof(CardAndWindowAtEveryScale))]
    public async Task Nothing_is_cut_off_at_any_scale(bool card, double scale)
    {
        var cut = await LookThread.RunAsync(() => Themed.CutOff(Shown(card, scale: scale)));

        Assert.Empty(cut);
    }

    [Theory]
    [MemberData(nameof(CardAndWindow))]
    public async Task Everything_that_is_given_stands_below_each_other(bool card)
    {
        var texts = await LookThread.RunAsync(() =>
        {
            var shown = Shown(card, buttons: ["Yeniden dene"]);
            return Themed.Parts<TextBlock>(shown).Select(text => (text.Text, Place: Place(shown, text))).ToList();
        });

        // In this order the Tab key and a screen reader go through them too. The title of a window stands in the bar of Windows.
        string[] expected = [Title, Text, "Adres", "Yeniden dene"];
        Assert.Equal(card ? expected : expected[1..], texts.Select(text => text.Text));
        Assert.All(texts.Zip(texts.Skip(1)), pair => Assert.True(pair.First.Place.Bottom < pair.Second.Place.Top, $"{pair}"));
    }

    [Theory]
    [MemberData(nameof(CardAndWindow))]
    public async Task What_is_not_given_takes_no_room(bool card)
    {
        var heights = await LookThread.RunAsync(() => new[]
        {
            Shown(card).RenderSize.Height,
            Shown(card, content: false).RenderSize.Height,
            Shown(card, content: false, buttons: []).RenderSize.Height,
            Shown(card, content: false, text: null, buttons: []).RenderSize.Height,
        });

        Assert.Equal(heights, heights.Distinct().OrderDescending());

        // What is left is the margin around the middle, and in the card the title.
        Assert.InRange(heights[^1], 30, 80);
    }

    [Theory]
    [MemberData(nameof(CardAndWindow))]
    public async Task The_buttons_stand_at_the_right_in_the_order_they_are_given_in(bool card)
    {
        var (first, last, text, width) = await LookThread.RunAsync(() =>
        {
            var shown = Shown(card);
            var adres = Themed.Parts<TextBlock>(shown).Single(text => text.Text == "Adres");
            return (Button(shown, "Vazgeç"), Button(shown, "Yeniden dene"), Place(shown, adres), shown.RenderSize.Width);
        });

        Assert.Equal(last.Left - 8, first.Right);
        Assert.Equal(text.Left, width - last.Right);
        Assert.Equal(first.Top, last.Top);
    }

    [Theory]
    [InlineData("Kaydetme", "Kaydet", "Vazgeç")]
    [InlineData("Vazgeç", "Kaydet", "Kaydetme")]
    public async Task A_button_that_is_not_shown_leaves_no_gap(string hidden, string first, string last)
    {
        var (left, right, end) = await LookThread.RunAsync(() =>
        {
            var shown = Shown(card: true, buttons: ["Kaydet", "Kaydetme", "Vazgeç"]);
            Themed.Parts<Button>(shown).Single(button => (string)button.Content == hidden).Visibility = Visibility.Collapsed;
            shown.UpdateLayout();
            return (Button(shown, first), Button(shown, last), Place(shown, Themed.Part<ButtonRow>(shown)).Right);
        });

        Assert.Equal(left.Right + 8, right.Left);
        Assert.Equal(end, right.Right);
    }

    /// <summary>A small window is as wide as its row wants to be, but for what WPF takes off or adds when it puts that onto whole pixels.</summary>
    [Theory]
    [MemberData(nameof(RowsAndScales))]
    public async Task A_window_that_is_made_for_a_row_of_buttons_has_them_all_in_one(string words, double scale)
    {
        var (buttons, height) = await LookThread.RunAsync(() =>
        {
            var shown = Shown(card: false, text: "Kaydedilmemiş değişiklikler var.", content: false, buttons: words.Split('|'), scale: scale);
            return (words.Split('|').Select(word => Button(shown, word)).ToList(), shown.RenderSize.Height);
        });

        Assert.Single(buttons.Select(button => button.Top).Distinct());
        Assert.All(buttons, button => Assert.InRange(button.Bottom, 0, height));
    }

    /// <summary>Two buttons and the gap between them are 208 wide. A row that did not break where a pixel is missing would take it from the first button.</summary>
    [Theory]
    [InlineData(208, 28)]
    [InlineData(207, 64)]
    public async Task A_row_breaks_as_soon_as_a_whole_pixel_is_missing(double room, double expected)
    {
        var height = await LookThread.RunAsync(() =>
        {
            var row = new ButtonRow { Width = room, Children = { new Button { Width = 100 }, new Button { Width = 100 } } };
            Themed.Show(row);
            return row.ActualHeight;
        });

        Assert.Equal(expected, height);
    }

    [Fact]
    public async Task A_button_there_is_no_room_for_stands_in_the_next_row_whole()
    {
        string[] words = ["Yalnız bu bilgisayarda dene", "Başka kullanıcıyla giriş", "Değiştir ve yeniden bağlan"];
        var (buttons, cut, width) = await LookThread.RunAsync(() =>
        {
            var shown = Shown(card: true, buttons: words);
            return (words.Select(word => Button(shown, word)).ToList(), Themed.CutOff(shown), shown.RenderSize.Width);
        });

        Assert.Empty(cut);
        Assert.Equal(buttons[0].Top, buttons[1].Top);
        Assert.Equal(buttons[0].Bottom + 8, buttons[2].Top);
        Assert.Equal(buttons[1].Right, buttons[2].Right);
        Assert.All(buttons, button => Assert.InRange(button.Left, 0, width));
    }

    [Theory]
    [MemberData(nameof(CardAndWindow))]
    public async Task What_is_written_stands_out_from_its_ground(bool card)
    {
        var (inks, line) = await LookThread.RunAsync(() => (Painting.Of(Shown(card), Themed.Colour("PageBrush")), Themed.Colour("LineBrush")));

        // The line around a card and above the buttons of a window only divides: nobody has to find it to use them.
        Assert.All(inks.Where(ink => ink.Colour != line), ink => Assert.True(ink.Contrast >= (ink.IsText ? 4.5 : 3), $"{ink}"));
        Assert.Equal(card ? 5 : 4, inks.Count(ink => ink.IsText));
    }

    [Fact]
    public async Task A_screen_reader_finds_the_card_by_its_title_and_everything_in_it_as_what_it_is()
    {
        var (name, kind, heading, inside) = await LookThread.RunAsync(() =>
        {
            var card = Shown(card: true);
            _ = new NoWindow { RootVisual = (Visual)card.Parent };
            var peer = UIElementAutomationPeer.CreatePeerForElement(card);
            var children = peer.GetChildren().Where(child => child.IsControlElement()).ToList();
            return (peer.GetName(), peer.GetAutomationControlType(), children[0].GetHeadingLevel(), children.Select(child => (child.GetAutomationControlType(), child.GetName())).ToList());
        });

        Assert.Equal((Title, AutomationControlType.Group, AutomationHeadingLevel.Level1), (name, kind, heading));
        Assert.Equal(
            [
                (AutomationControlType.Text, Title),
                (AutomationControlType.Text, Text),
                (AutomationControlType.Text, "Adres"),
                (AutomationControlType.Button, "Vazgeç"),
                (AutomationControlType.Button, "Yeniden dene"),
            ],
            inside);
    }

    [Fact]
    public async Task A_window_that_builds_on_the_small_one_looks_like_it_and_shows_where_the_keyboard_is()
    {
        var (styled, ring) = await LookThread.RunAsync(() =>
        {
            var window = new Settings { Buttons = new ButtonRow { Children = { new Button { Content = "Tamam" } } } };
            var inside = Themed.Inside(window);
            return (window.Style == Themed.Theme[typeof(SmallWindow)], AdornerLayer.GetAdornerLayer(Themed.Part<Button>(inside)) is not null);
        });

        Assert.True(styled);
        Assert.True(ring);
    }

    private static FrameworkElement Shown(bool card, string? text = Text, bool content = true, string[]? buttons = null, double scale = 1)
    {
        var more = content ? new TextBlock { Text = "Adres" } : null;
        ButtonRow? row = null;
        foreach (var word in buttons ?? ["Vazgeç", "Yeniden dene"])
        {
            (row ??= new ButtonRow()).Children.Add(new Button { Content = word });
        }

        if (!card)
        {
            return Themed.Inside(new SmallWindow { Title = Title, Text = text, Content = more, Buttons = row }, scale);
        }

        var made = new Card { Title = Title, Text = text, Content = more, Buttons = row };
        var stage = new ContentControl { Resources = Themed.Theme, Style = (Style)Themed.Theme["Ground"], Content = made };
        Themed.Lay(stage, new Size(600, 400), scale);
        return made;
    }

    private static Rect Button(FrameworkElement shown, string words) => Place(shown, Themed.Parts<Button>(shown).Single(button => (string)button.Content == words));

    private static Rect Place(FrameworkElement shown, FrameworkElement part) => part.TransformToAncestor(shown).TransformBounds(new Rect(part.RenderSize));

    private sealed class Settings : SmallWindow;
}

using System.Text.RegularExpressions;

namespace Otomasyon.Desktop.Tests.Look;

/// <summary>The colours have one place, and a window that puts two of them together itself can rely on the pairs named here. The controls are checked in StatesTests.</summary>
public sealed partial class ColoursTests
{
    [Theory]
    [InlineData("TextBrush", "PageBrush")]
    [InlineData("TextBrush", "WhiteBrush")]
    [InlineData("QuietTextBrush", "PageBrush")]
    [InlineData("QuietTextBrush", "WhiteBrush")]
    [InlineData("FineBrush", "PageBrush")]
    [InlineData("FineBrush", "WhiteBrush")]
    [InlineData("WarningBrush", "PageBrush")]
    [InlineData("WarningBrush", "WhiteBrush")]
    [InlineData("ErrorBrush", "PageBrush")]
    [InlineData("ErrorBrush", "WhiteBrush")]
    [InlineData("WhiteBrush", "PanelHeadBrush")]
    [InlineData("WhiteBrush", "NavyBrush")]
    [InlineData("WhiteBrush", "LighterNavyBrush")]
    [InlineData("QuietTextOnNavyBrush", "PanelHeadBrush")]
    [InlineData("QuietTextOnNavyBrush", "NavyBrush")]
    [InlineData("QuietTextOnNavyBrush", "LighterNavyBrush")]
    [InlineData("WarningOnNavyBrush", "NavyBrush")]
    [InlineData("WarningOnNavyBrush", "LighterNavyBrush")]
    public async Task Text_of_the_one_colour_can_be_read_on_the_other(string text, string ground)
    {
        var ink = await LookThread.RunAsync(() => new Ink(text, Themed.Colour(text), Themed.Colour(ground), IsText: true));

        Assert.True(ink.Contrast >= 4.5, $"{ink.Contrast:0.00}:1");
    }

    /// <summary>The ring of the keyboard lies on rows that are chosen or under the mouse too, and so do the icons of the menu. Of the grounds of a row the chosen one is the darkest.</summary>
    [Theory]
    [InlineData("AccentBrush", "ChosenBrush")]
    [InlineData("AccentBrush", "UnderMouseBrush")]
    [InlineData("WhiteBrush", "PressedOnNavyBrush")]
    [InlineData("StokBrush", "ChosenBrush")]
    [InlineData("DepoIslemleriBrush", "ChosenBrush")]
    [InlineData("MusteriBrush", "ChosenBrush")]
    [InlineData("EsdegerlikBrush", "ChosenBrush")]
    [InlineData("TanimlarBrush", "ChosenBrush")]
    [InlineData("SistemBrush", "ChosenBrush")]
    public async Task A_sign_of_the_one_colour_is_seen_on_the_other(string sign, string ground)
    {
        var ink = await LookThread.RunAsync(() => new Ink(sign, Themed.Colour(sign), Themed.Colour(ground), IsText: false));

        Assert.True(ink.Contrast >= 3, $"{ink.Contrast:0.00}:1");
    }

    /// <summary>With how much shines through in front, or in short, it is a colour too.</summary>
    [Theory]
    [InlineData("#E7EDF4")]
    [InlineData("#FFE7EDF4")]
    [InlineData("#EEE")]
    public void A_colour_is_found_however_long_its_number_is(string number) => Assert.Matches(Colour(), $"""<Border Background="{number}" />""");

    [Fact]
    public void No_file_of_a_window_but_one_names_a_colour() => Assert.Equal(["Colours.xaml"], WindowFiles.With(Colour()));

    /// <summary>A number, one of the colours .NET and Windows have names for, or such a name as the value in a XAML file.</summary>
    [GeneratedRegex("""#[0-9A-Fa-f]{3,8}\b|\b(Colors|Brushes|SystemColors)\b|Color\.From|(Brush|Background|Foreground|Fill|Stroke|Color)"?( Value)?="(?!Transparent|\{)[A-Za-z]""")]
    private static partial Regex Colour();
}

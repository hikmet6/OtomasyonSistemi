using MudBlazor;

namespace Otomasyon.Desktop.Pages;

/// <summary>
/// The colours and the letters of the pages in a tab: body text of 13 px, as in the other programs of a desk. How high a row and a field are, MudBlazor's theme
/// cannot say; that stands in css/desktop.css, with the same colours once more, because a style sheet cannot read them here. The windows around the pages have
/// them in Look/Colours.xaml. Tests hold the three together.
/// </summary>
internal static class DesktopTheme
{
    public const string Navy = "#17324D";
    public const string Accent = "#1F6FB2";
    public const string Page = "#F4F6F9";
    public const string Line = "#D5DCE4";
    public const string Text = "#1B2733";
    public const string QuietText = "#51606F";

    /// <summary>The edge of a field, darker than a line between rows: without it nobody sees where the field is.</summary>
    public const string Edge = "#788797";

    // MudBlazor's own four are too light to carry white letters or to be read on white.
    public const string Error = "#B3261E";
    public const string Warning = "#8F5600";
    public const string Success = "#1E7B45";
    public const string Info = "#0E7490";

    private static readonly string[] Letters = ["Segoe UI", "sans-serif"];

    public static readonly MudTheme Theme = new()
    {
        PaletteLight = new PaletteLight
        {
            Primary = Accent,
            Secondary = QuietText,
            Error = Error,
            Warning = Warning,
            Success = Success,
            Info = Info,
            Dark = Navy,
            TextPrimary = Text,
            TextSecondary = QuietText,
            ActionDefault = QuietText,
            Background = Page,
            BackgroundGray = Page,
            LinesDefault = Line,
            LinesInputs = Edge,
            TableLines = Line,
            Divider = Line,
        },
        Typography = new Typography
        {
            Default = new DefaultTypography { FontFamily = Letters, FontSize = "0.8125rem", LineHeight = "1.45", LetterSpacing = "normal" },
            H4 = new H4Typography { FontFamily = Letters, FontSize = "1.125rem", FontWeight = "600", LineHeight = "1.35", LetterSpacing = "normal" },
            H5 = new H5Typography { FontFamily = Letters, FontSize = "1rem", FontWeight = "600", LineHeight = "1.4", LetterSpacing = "normal" },
            H6 = new H6Typography { FontFamily = Letters, FontSize = "0.9375rem", FontWeight = "600", LineHeight = "1.4", LetterSpacing = "normal" },
            Subtitle1 = new Subtitle1Typography { FontFamily = Letters, FontSize = "0.8125rem", LineHeight = "1.45", LetterSpacing = "normal" },
            Subtitle2 = new Subtitle2Typography { FontFamily = Letters, FontSize = "0.8125rem", FontWeight = "600", LineHeight = "1.45", LetterSpacing = "normal" },
            Body1 = new Body1Typography { FontFamily = Letters, FontSize = "0.8125rem", LineHeight = "1.45", LetterSpacing = "normal" },
            Body2 = new Body2Typography { FontFamily = Letters, FontSize = "0.8125rem", LineHeight = "1.45", LetterSpacing = "normal" },
            Button = new ButtonTypography { FontFamily = Letters, FontSize = "0.8125rem", FontWeight = "600", LineHeight = "1.45", LetterSpacing = "normal", TextTransform = "none" },
            Caption = new CaptionTypography { FontFamily = Letters, FontSize = "0.75rem", LineHeight = "1.4", LetterSpacing = "normal" },
        },
    };
}

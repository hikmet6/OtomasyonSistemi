namespace Otomasyon.Desktop.Windows;

/// <summary>
/// Where a window stands when it is not maximised: in pixels, counted over all screens together, with the scale of its screen (1.25 at 125 %), which is how many of
/// them make one unit of WPF there.
/// </summary>
public sealed record WindowPlace(int Left, int Top, int Width, int Height, double Scale, bool IsMaximised)
{
    public const double LeastWidth = 1024;
    public const double LeastHeight = 640;

    private const double TitleHeight = 32;

    /// <summary>Of the title bar so much has to be on a screen that one sees it, gets hold of it and can drag the window from there.</summary>
    private const double EnoughOfTitle = 200;

    /// <summary>The place to use with the screens that are there now: this one, or the middle of the main screen when its title bar is on none of them.</summary>
    public WindowPlace FitTo(IReadOnlyList<ScreenArea> screens)
    {
        if (screens.Where(HasEnoughOfTitle).MaxBy(TitleSeenOn) is not { } screen)
        {
            return InTheMiddle(screens);
        }

        var (width, height) = SizeOn(screen);
        if (width == Width && height == Height)
        {
            return this with { Scale = screen.Scale }; // Also when it reaches over the edge: somebody put it there.
        }

        // With another size it would reach over the edge of itself, and take its buttons with it.
        return new WindowPlace(
            Math.Clamp(Left, screen.Left, screen.Left + screen.Width - width),
            Math.Clamp(Top, screen.Top, screen.Top + screen.Height - height),
            width, height, screen.Scale, IsMaximised);
    }

    public WindowPlace InTheMiddle(IReadOnlyList<ScreenArea> screens)
    {
        if (screens.FirstOrDefault(screen => screen.IsMain) is not { } main)
        {
            return this;
        }

        var (width, height) = SizeOn(main);
        return new WindowPlace(
            main.Left + ((main.Width - width) / 2), main.Top + ((main.Height - height) / 2), width, height, main.Scale, IsMaximised);
    }

    private bool HasEnoughOfTitle(ScreenArea screen) =>
        TitleSeenOn(screen) >= EnoughOfTitle * Scale
        && Shared(Top, TitleHeight * Scale, screen.Top, screen.Height) >= TitleHeight * Scale / 2;

    private double TitleSeenOn(ScreenArea screen) => Shared(Left, Width, screen.Left, screen.Width);

    /// <summary>As large in units as it was, not below the least, and never larger than the screen: a small one may have no room for the least.</summary>
    private (int Width, int Height) SizeOn(ScreenArea screen) =>
        (Side(Width, LeastWidth, screen.Width, screen.Scale), Side(Height, LeastHeight, screen.Height, screen.Scale));

    private int Side(int was, double least, int most, double scale) =>
        (int)Math.Min(Math.Max(Math.Round(was / Scale * scale), Math.Ceiling(least * scale)), most);

    /// <summary>How much two stretches have in common; below zero when there is a gap between them.</summary>
    private static double Shared(double start, double length, double otherStart, double otherLength) =>
        Math.Min(start + length, otherStart + otherLength) - Math.Max(start, otherStart);
}

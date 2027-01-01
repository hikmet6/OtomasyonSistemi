using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Otomasyon.Desktop.Tests.Look;

public sealed class SharpTextTests
{
    [Theory]
    [InlineData(1, TextFormattingMode.Display)]
    [InlineData(1.25, TextFormattingMode.Ideal)]
    [InlineData(1.5, TextFormattingMode.Ideal)]
    [InlineData(2, TextFormattingMode.Ideal)]
    public async Task Letters_keep_to_whole_pixels_only_on_a_screen_of_100_percent(double scale, TextFormattingMode expected)
    {
        var mode = await LookThread.RunAsync(() =>
        {
            var text = new TextBlock();
            var ground = new ContentControl { Content = text };
            VisualTreeHelper.SetRootDpi(ground, new DpiScale(scale, scale));
            ground.Style = (Style)Themed.Theme["Ground"];
            ground.ApplyTemplate();
            return TextOptions.GetTextFormattingMode(text);
        });

        Assert.Equal(expected, mode);
    }

    [Fact]
    public async Task A_window_that_moves_to_another_screen_fits_its_letters_to_it()
    {
        var modes = await LookThread.RunAsync(() =>
        {
            var window = new Window { Style = (Style)Themed.Theme["Ground"] };
            return new[] { 1, 1.5, 1 }.Select(scale =>
            {
                VisualTreeHelper.SetRootDpi(window, new DpiScale(scale, scale));
                return TextOptions.GetTextFormattingMode(window);
            }).ToList();
        });

        Assert.Equal([TextFormattingMode.Display, TextFormattingMode.Ideal, TextFormattingMode.Display], modes);
    }

    /// <summary>A menu is the same one every time it opens, and each time it may open on another screen.</summary>
    [Fact]
    public async Task What_opens_anew_fits_its_letters_anew()
    {
        var modes = await LookThread.RunAsync(() =>
        {
            var menu = new ContextMenu { Style = (Style)Themed.Theme["Ground"] };
            return new[] { 1, 1.5, 1 }.Select(scale =>
            {
                VisualTreeHelper.SetRootDpi(menu, new DpiScale(scale, scale));
                menu.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
                return TextOptions.GetTextFormattingMode(menu);
            }).ToList();
        });

        Assert.Equal([TextFormattingMode.Display, TextFormattingMode.Ideal, TextFormattingMode.Display], modes);
    }
}

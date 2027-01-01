using System.Windows;
using System.Windows.Media;

namespace Otomasyon.Desktop.Look;

/// <summary>
/// Letters that begin on whole pixels are the sharpest at 100 %, where the stroke of a letter is one pixel wide. On a screen with a larger scale
/// the same rule makes the gaps between them uneven, so there they stand where the font wants them. To be set on what stands alone on the screen,
/// a window, a menu, a tooltip; what is in it inherits it.
/// </summary>
public static class SharpText
{
    public static readonly DependencyProperty IsOnProperty = DependencyProperty.RegisterAttached(
        "IsOn", typeof(bool), typeof(SharpText), new PropertyMetadata(false, OnIsOnChanged));

    public static bool GetIsOn(DependencyObject element) => (bool)element.GetValue(IsOnProperty);

    public static void SetIsOn(DependencyObject element, bool value) => element.SetValue(IsOnProperty, value);

    private static void OnIsOnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element || e.NewValue is not true)
        {
            return;
        }

        Fit(element);

        // Only now it is known on which screen it stands: a menu or a tooltip is shown anew every time, a window also moves to another screen.
        element.Loaded += (_, _) => Fit(element);
        if (element is Window window)
        {
            window.DpiChanged += (_, _) => Fit(window);
        }
    }

    private static void Fit(FrameworkElement element) =>
        TextOptions.SetTextFormattingMode(element, VisualTreeHelper.GetDpi(element).DpiScaleX > 1 ? TextFormattingMode.Ideal : TextFormattingMode.Display);
}

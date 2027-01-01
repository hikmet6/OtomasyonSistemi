using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Otomasyon.Desktop.Tests.Look;

/// <summary>
/// Where the keys of a test come from. A real window, also a hidden one, would take the keyboard away from whoever is working at the computer
/// while the tests run.
/// </summary>
internal sealed class NoWindow : PresentationSource
{
    public override Visual? RootVisual { get; set; }

    public override bool IsDisposed => false;

    /// <returns>Whether someone took the key.</returns>
    public static bool Press(Key key, UIElement element)
    {
        var press = new KeyEventArgs(Keyboard.PrimaryDevice, new NoWindow(), 0, key) { RoutedEvent = Keyboard.KeyDownEvent };
        element.RaiseEvent(press);
        return press.Handled;
    }

    protected override CompositionTarget? GetCompositionTargetCore() => null;
}

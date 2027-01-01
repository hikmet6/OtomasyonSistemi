using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Otomasyon.Desktop.Tests.Look;

/// <summary>
/// What a test uses where WPF asks for a window: the keys come from it, and what stands in it counts as visible. A real window, also a hidden one,
/// would take the keyboard away from whoever is working at the computer while the tests run.
/// </summary>
internal sealed class NoWindow : PresentationSource
{
    private Visual? _root;

    public override Visual? RootVisual
    {
        get => _root;
        set
        {
            var before = _root;
            _root = value;
            RootChanged(before, value);
        }
    }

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

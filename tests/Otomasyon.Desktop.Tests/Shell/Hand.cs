using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Otomasyon.Desktop.Tests.Look;
using WpfMouse = System.Windows.Input.Mouse;

namespace Otomasyon.Desktop.Tests.Shell;

/// <summary>What a person does in the frame, without a mouse, a keyboard or a window, and with all that comes of it.</summary>
internal static class Hand
{
    /// <summary>Clicks as a screen reader does: the button does everything that it does for the mouse.</summary>
    public static void Click(ButtonBase button) => Do(button, () =>
    {
        switch (UIElementAutomationPeer.CreatePeerForElement(button))
        {
            case ISelectionItemProvider tab:
                tab.Select();
                break;
            case IInvokeProvider other:
                other.Invoke();
                break;
        }
    });

    public static void MiddleClick(UIElement element) => Mouse(element, element, MouseButton.Middle);

    /// <summary>Presses a button of the mouse over one element and lets go of it over another, or over the same.</summary>
    public static void Mouse(UIElement down, UIElement up, MouseButton button = MouseButton.Left) => Do(down, () =>
    {
        Raise(down, WpfMouse.PreviewMouseDownEvent, WpfMouse.MouseDownEvent);
        Raise(up, WpfMouse.PreviewMouseUpEvent, WpfMouse.MouseUpEvent);

        void Raise(UIElement over, params RoutedEvent[] events)
        {
            foreach (var what in events)
            {
                over.RaiseEvent(new MouseButtonEventArgs(WpfMouse.PrimaryDevice, 0, button) { RoutedEvent = what });
            }
        }
    });

    /// <summary>Presses a key on an element that has the keyboard.</summary>
    public static void Press(Key key, UIElement element) => Do(element, () =>
    {
        foreach (var what in new[] { Keyboard.PreviewKeyDownEvent, Keyboard.KeyDownEvent })
        {
            var press = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(element), 0, key) { RoutedEvent = what };
            element.RaiseEvent(press);
            if (press.Handled)
            {
                break;
            }
        }
    });

    private static void Do(UIElement element, Action what)
    {
        Assert.True(element.IsVisible, "Nobody can press what is not seen.");
        var root = (UIElement)PresentationSource.FromVisual(element).RootVisual;
        what();
        LookThread.DoEvents();
        root.UpdateLayout();
    }
}

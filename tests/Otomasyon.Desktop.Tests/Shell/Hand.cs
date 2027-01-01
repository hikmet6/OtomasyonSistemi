using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Otomasyon.Desktop.Tests.Look;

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

    public static void MiddleClick(UIElement element) => Do(element, () =>
    {
        foreach (var what in new[] { Mouse.MouseDownEvent, Mouse.MouseUpEvent })
        {
            element.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Middle) { RoutedEvent = what });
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

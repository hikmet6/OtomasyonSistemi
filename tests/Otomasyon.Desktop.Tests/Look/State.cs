using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Otomasyon.Desktop.Tests.Look;

public enum State
{
    Usual,
    UnderMouse,
    Pressed,
    Keyboard,
    SwitchedOff,
}

/// <summary>
/// Puts an element into a state that otherwise a mouse or the keyboard of a real window brings about. WPF keeps these properties to itself, so
/// their keys are read by reflection; the styles only see the properties and cannot tell the difference.
/// </summary>
internal static class States
{
    private static readonly DependencyPropertyKey UnderMouse = Key(typeof(UIElement), "IsMouseOverPropertyKey");
    private static readonly DependencyPropertyKey Pressed = Key(typeof(ButtonBase), "IsPressedPropertyKey");
    private static readonly DependencyPropertyKey PressedRow = Key(typeof(MenuItem), "IsPressedPropertyKey");
    private static readonly DependencyPropertyKey HighlightedRow = Key(typeof(MenuItem), "IsHighlightedPropertyKey");
    private static readonly DependencyPropertyKey HighlightedChoice = Key(typeof(ComboBoxItem), "IsHighlightedPropertyKey");
    private static readonly DependencyPropertyKey KeyboardWithin = Key(typeof(UIElement), "IsKeyboardFocusWithinPropertyKey");

    /// <param name="element">An element that stands in a Grid of its own, where the ring of the keyboard is laid over it as WPF does.</param>
    public static void Put(FrameworkElement element, State state)
    {
        switch (state)
        {
            case State.Usual:
                break;
            case State.SwitchedOff:
                element.IsEnabled = false;
                break;
            case State.Keyboard:
                PutKeyboard(element);
                break;
            case State.Pressed:
                PutMouse(element);
                switch (element)
                {
                    case ButtonBase button:
                        button.SetValue(Pressed, true);
                        break;
                    case MenuItem row:
                        row.SetValue(PressedRow, true);
                        break;
                }

                break;
            case State.UnderMouse:
                PutMouse(element);
                break;
        }

        element.UpdateLayout();
    }

    /// <summary>Only what an element knows of the keyboard, without the ring: to go with it from one element to the next.</summary>
    public static void PutKeyboardInto(UIElement element, bool isIn) => element.SetValue(KeyboardWithin, isIn);

    private static void PutMouse(FrameworkElement element)
    {
        element.SetValue(UnderMouse, true);
        Highlight(element);

        // In a tree the mouse is over every item above the row too, so its style asks the row alone.
        if (element is TreeViewItem item)
        {
            Themed.Part<Border>(item, "Row").SetValue(UnderMouse, true);
        }
    }

    private static void PutKeyboard(FrameworkElement element)
    {
        PutKeyboardInto(element, true);
        Highlight(element);
        if (element.FocusVisualStyle is { } ring)
        {
            ((Grid)element.Parent).Children.Add(new Control { Style = ring });
        }
    }

    /// <summary>In menus and lists of choices the mouse and the arrow keys mark a row in one and the same way.</summary>
    private static void Highlight(FrameworkElement element)
    {
        switch (element)
        {
            case MenuItem row:
                row.SetValue(HighlightedRow, true);
                break;
            case ComboBoxItem choice:
                choice.SetValue(HighlightedChoice, true);
                break;
        }
    }

    private static DependencyPropertyKey Key(Type owner, string name) =>
        (DependencyPropertyKey)owner.GetField(name, BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
}

using System.Reflection;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Otomasyon.Desktop.Tests.Look;

namespace Otomasyon.Desktop.Tests;

/// <summary>An element as in a window of a given size, without one: what somebody sees in it and can do there, by the words on it.</summary>
internal sealed class Seen
{
    /// <summary>WPF has a way to it for the mouse and one for screen readers, and that one comes only after a while.</summary>
    private static readonly MethodInfo Click = typeof(ButtonBase).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!;

    private readonly FrameworkElement root;
    private readonly NoWindow source;

    /// <summary>The window around it, which is not opened and so does not ask again how much its content wants.</summary>
    private readonly Window? window;

    private IInputElement? asked;

    /// <param name="element">An element without a parent.</param>
    /// <param name="size">The room it gets, in the units of WPF; that of a small screen if nothing else is said.</param>
    public Seen(FrameworkElement element, Size? size = null, double scale = 1)
    {
        root = new ContentControl
        {
            Resources = Themed.Theme,
            Style = (Style)Themed.Theme["Ground"],
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            Content = element,
        };
        Themed.Lay(root, size ?? new Size(1366, 704), scale);
        source = new NoWindow { RootVisual = root };
        root.AddHandler(System.Windows.Input.Keyboard.PreviewGotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) => asked = e.NewFocus));
    }

    private Seen(Window window)
    {
        this.window = window;
        root = Themed.Inside(window);
        source = new NoWindow();
    }

    public IReadOnlyList<string> Texts => [.. All<TextBlock>().Select(text => text.Text).Where(text => text.Length > 0)];

    public IReadOnlyList<string> Buttons => [.. All<Button>().Select(Name)];

    /// <summary>What a screen reader says of a part first.</summary>
    public static string Name(FrameworkElement part) => UIElementAutomationPeer.CreatePeerForElement(part).GetName();

    /// <summary>What a window shows, which is not opened.</summary>
    public static Seen In(Window window) => new(window);

    /// <summary>The parts of a kind that stand there and are not hidden, by themselves or through what they stand in.</summary>
    public IReadOnlyList<T> All<T>()
        where T : FrameworkElement
    {
        LayOut();
        return [.. Below<T>(root)];
    }

    public T The<T>()
        where T : FrameworkElement => Assert.Single(All<T>());

    public Button Button(string name) => Assert.Single(All<Button>(), button => Name(button) == name);

    /// <summary>As the mouse does it, or Space on the button; one that is switched off cannot be pressed.</summary>
    public void Press(string name)
    {
        var button = Button(name);
        Assert.True(button.IsEnabled, $"{name} is switched off.");
        Click.Invoke(button, BindingFlags.DoNotWrapExceptions, null, null, null);
    }

    /// <summary>Enter, wherever the keyboard is: it presses the button that is there for that.</summary>
    public void Enter() => Key("\r");

    public void Escape() => Key("\e");

    /// <summary>From now on it is in a window that somebody works in.</summary>
    public void StandInActiveWindow() => StandInWindow.Around(root, isActive: true);

    /// <summary>
    /// Which part wanted the keyboard last and could take it at that moment, and none any more when this was asked. Without a window WPF gives it to none, but it
    /// says each time who is to have it.
    /// </summary>
    public IInputElement? Asked()
    {
        var last = asked;
        asked = null;
        return last;
    }

    /// <summary>Which part has the keyboard, or would have it if this were a window.</summary>
    public IInputElement? Keyboard()
    {
        LayOut();
        return FocusManager.GetFocusedElement(FocusManager.GetFocusScope(root));
    }

    private void Key(string key)
    {
        LayOut();
        AccessKeyManager.ProcessKey(source, key, isMultiple: false);
    }

    /// <summary>What is new stands in its place.</summary>
    private void LayOut()
    {
        if (window is not null && !root.IsMeasureValid)
        {
            Themed.SizeToContent(window, root);
        }

        root.UpdateLayout();
    }

    private static IEnumerable<T> Below<T>(DependencyObject above)
        where T : FrameworkElement
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(above); index++)
        {
            var child = VisualTreeHelper.GetChild(above, index);
            if (child is UIElement { Visibility: not Visibility.Visible })
            {
                continue;
            }

            if (child is T part)
            {
                yield return part;
            }

            foreach (var below in Below<T>(child))
            {
                yield return below;
            }
        }
    }
}

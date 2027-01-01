using System.Windows;

namespace Otomasyon.Desktop.Look;

/// <summary>
/// A window of ours that asks or says one thing: its Title in the bar of Windows, a text, room for more, which is its Content, and buttons at the
/// right. It is as large as what is in it and stands in the middle of its Owner. Enter and Escape press the buttons that are IsDefault and IsCancel.
/// </summary>
public class SmallWindow : Window
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(SmallWindow));

    public static readonly DependencyProperty ButtonsProperty = DependencyProperty.Register(nameof(Buttons), typeof(ButtonRow), typeof(SmallWindow));

    public SmallWindow()
    {
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        // WPF looks a style up under the very type of a window: one that builds on this would go without.
        SetResourceReference(StyleProperty, typeof(SmallWindow));
    }

    public string? Text
    {
        get => (string?)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public ButtonRow? Buttons
    {
        get => (ButtonRow?)GetValue(ButtonsProperty);
        set => SetValue(ButtonsProperty, value);
    }
}

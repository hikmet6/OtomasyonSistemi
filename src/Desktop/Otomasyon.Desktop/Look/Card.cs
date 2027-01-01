using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace Otomasyon.Desktop.Look;

/// <summary>
/// The quiet card in the middle of a window that shows nothing else: signing in, waiting for an approval, an error. A title, a text, room for more,
/// which is its Content, and buttons. What is not given takes no room.
/// </summary>
public sealed class Card : ContentControl
{
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(Card));

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(Card));

    public static readonly DependencyProperty ButtonsProperty = DependencyProperty.Register(nameof(Buttons), typeof(ButtonRow), typeof(Card));

    public string? Title
    {
        get => (string?)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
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

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(Card card) : FrameworkElementAutomationPeer(card)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;

        protected override string GetClassNameCore() => nameof(Card);

        // WPF would call it by the text of its Content.
        protected override string GetNameCore() => AutomationProperties.GetName(card) is { Length: > 0 } name ? name : card.Title ?? "";
    }
}

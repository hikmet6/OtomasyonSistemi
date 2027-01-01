using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;

namespace Otomasyon.Desktop.Look;

/// <summary>A button of the navy rail at the left edge of the window: an icon over one short word, which is its Content, and how much is waiting behind it.</summary>
public sealed class RailButton : Button
{
    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(nameof(Icon), typeof(string), typeof(RailButton));

    public static readonly DependencyProperty CountProperty = Badge.CountProperty.AddOwner(typeof(RailButton), new PropertyMetadata(null, OnCountChanged));

    public static readonly DependencyProperty PanelOpenProperty = DependencyProperty.Register(
        nameof(PanelOpen), typeof(bool?), typeof(RailButton), new PropertyMetadata(null, OnPanelOpenChanged));

    /// <summary>One of MudBlazor's icon texts.</summary>
    public string? Icon
    {
        get => (string?)GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    /// <summary>Null when it is unknown.</summary>
    public int? Count
    {
        get => (int?)GetValue(CountProperty);
        set => SetValue(CountProperty, value);
    }

    /// <summary>Whether the panel it opens stands beside the rail now; null for a button that opens none. A click does not change it, the window does.</summary>
    public bool? PanelOpen
    {
        get => (bool?)GetValue(PanelOpenProperty);
        set => SetValue(PanelOpenProperty, value);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private static void OnCountChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (UIElementAutomationPeer.FromElement((RailButton)d) is Peer peer)
        {
            peer.RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, peer.NameWith((int?)e.OldValue), peer.NameWith((int?)e.NewValue));
        }
    }

    private static void OnPanelOpenChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (UIElementAutomationPeer.FromElement((RailButton)d) is Peer peer)
        {
            peer.RaisePropertyChangedEvent(ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty, StateOf((bool?)e.OldValue), StateOf((bool?)e.NewValue));
        }
    }

    private static ExpandCollapseState StateOf(bool? open) => open is true ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;

    /// <summary>Says the number with the word, and for a button with a panel whether it is open.</summary>
    private sealed class Peer(RailButton button) : ButtonAutomationPeer(button), IExpandCollapseProvider
    {
        public ExpandCollapseState ExpandCollapseState => StateOf(button.PanelOpen);

        public void Expand() => PressWhile(open: false);

        public void Collapse() => PressWhile(open: true);

        public override object? GetPattern(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.ExpandCollapse ? (button.PanelOpen is null ? null : this) : base.GetPattern(patternInterface);

        public string NameWith(int? count) => count > 0 ? $"{base.GetNameCore()}, {count}" : base.GetNameCore();

        protected override string GetNameCore() => NameWith(button.Count);

        private void PressWhile(bool open)
        {
            if (button.PanelOpen == open)
            {
                ((IInvokeProvider)this).Invoke();
            }
        }
    }
}

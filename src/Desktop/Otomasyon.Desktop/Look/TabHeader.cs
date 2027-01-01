using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Otomasyon.Desktop.Look;

/// <summary>What a tab shows in place of its icon while its page is not there.</summary>
public enum TabMark
{
    None,
    Starting,
    Broken,
}

/// <summary>
/// A tab in the strip: icon, name and cross. A click runs Command, the cross runs CloseCommand, both with CommandParameter; neither changes anything
/// here, the window does. With the keyboard one comes to the chosen tab, from there with the arrows to the others.
/// </summary>
public sealed class TabHeader : ButtonBase
{
    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(nameof(Icon), typeof(string), typeof(TabHeader));

    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title), typeof(string), typeof(TabHeader), new PropertyMetadata("", OnLabelChanged));

    public static readonly DependencyProperty MarkProperty = DependencyProperty.Register(
        nameof(Mark), typeof(TabMark), typeof(TabHeader), new PropertyMetadata(TabMark.None, OnLabelChanged));

    /// <summary>The strip scrolls to a tab that is chosen.</summary>
    public static readonly DependencyProperty IsSelectedProperty = DependencyProperty.Register(
        nameof(IsSelected), typeof(bool), typeof(TabHeader), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentArrange, OnIsSelectedChanged));

    public static readonly DependencyProperty CanCloseProperty = DependencyProperty.Register(
        nameof(CanClose), typeof(bool), typeof(TabHeader), new PropertyMetadata(true));

    public static readonly DependencyProperty CloseCommandProperty = DependencyProperty.Register(nameof(CloseCommand), typeof(ICommand), typeof(TabHeader));

    private static readonly DependencyPropertyKey LabelKey = DependencyProperty.RegisterReadOnly(nameof(Label), typeof(string), typeof(TabHeader), new PropertyMetadata(""));

    public static readonly DependencyProperty LabelProperty = LabelKey.DependencyProperty;

    /// <summary>One of MudBlazor's icon texts.</summary>
    public string? Icon
    {
        get => (string?)GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public TabMark Mark
    {
        get => (TabMark)GetValue(MarkProperty);
        set => SetValue(MarkProperty, value);
    }

    public bool IsSelected
    {
        get => (bool)GetValue(IsSelectedProperty);
        set => SetValue(IsSelectedProperty, value);
    }

    /// <summary>False for the one tab that is always open: it has no cross.</summary>
    public bool CanClose
    {
        get => (bool)GetValue(CanCloseProperty);
        set => SetValue(CanCloseProperty, value);
    }

    public ICommand? CloseCommand
    {
        get => (ICommand?)GetValue(CloseCommandProperty);
        set => SetValue(CloseCommandProperty, value);
    }

    /// <summary>The whole name, and in words what its mark says: for the tooltip and for a screen reader.</summary>
    public string Label => (string)GetValue(LabelProperty);

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private static void OnLabelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var tab = (TabHeader)d;
        var before = tab.Label;
        tab.SetValue(LabelKey, tab.Mark switch
        {
            TabMark.Starting => LookTexts.Starting(tab.Title),
            TabMark.Broken => LookTexts.Broken(tab.Title),
            _ => tab.Title,
        });
        UIElementAutomationPeer.FromElement(tab)?.RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, before, tab.Label);
    }

    private static void OnIsSelectedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true)
        {
            UIElementAutomationPeer.FromElement((TabHeader)d)?.RaiseAutomationEvent(AutomationEvents.SelectionItemPatternOnElementSelected);
        }
    }

    /// <summary>A tab one chooses, as in every other program with tabs, and not a button one presses.</summary>
    private sealed class Peer(TabHeader tab) : ButtonBaseAutomationPeer(tab), ISelectionItemProvider
    {
        public bool IsSelected => tab.IsSelected;

        public IRawElementProviderSimple? SelectionContainer =>
            VisualTreeHelper.GetParent(tab) is TabStripPanel strip && CreatePeerForElement(strip) is { } peer ? ProviderFromPeer(peer) : null;

        public void Select()
        {
            if (!IsEnabled())
            {
                throw new ElementNotEnabledException();
            }

            // Later, as WPF presses a button for a screen reader: whoever asked is not kept waiting for what the click brings about.
            tab.Dispatcher.BeginInvoke(DispatcherPriority.Input, tab.OnClick);
        }

        public void AddToSelection() => Select();

        public void RemoveFromSelection() => throw new InvalidOperationException();

        public override object? GetPattern(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.SelectionItem ? this : base.GetPattern(patternInterface);

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.TabItem;

        protected override string GetClassNameCore() => nameof(TabHeader);

        protected override string GetNameCore() => tab.Label;
    }
}

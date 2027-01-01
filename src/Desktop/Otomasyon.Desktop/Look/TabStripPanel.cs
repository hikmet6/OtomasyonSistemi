using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Otomasyon.Desktop.Look;

/// <summary>
/// The strip of tabs. Its TabHeaders stand side by side in the order they have in Children; whatever else is in it, the "+", stands right behind the
/// last one. Too many for the room are scrolled with the wheel, and by themselves to the tab that is chosen or that the keyboard comes to.
/// </summary>
public sealed class TabStripPanel : Panel
{
    private const double Fading = 24;

    private TabStripLayout? _layout;
    private double _offset;

    /// <summary>The chosen tab the strip has been scrolled to, and in which room; what the wheel does after that stands until one of the two is another.</summary>
    private (TabHeader Chosen, double Room)? _shown;

    public TabStripPanel() => RequestBringIntoView += OnRequestBringIntoView;

    private List<TabHeader> Tabs => [.. InternalChildren.OfType<TabHeader>()];

    private IEnumerable<UIElement> Behind => InternalChildren.Cast<UIElement>().Where(child => child is not TabHeader);

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var child in Behind)
        {
            child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
        }

        var layout = LayOut(availableSize.Width);
        foreach (var tab in Tabs)
        {
            tab.Measure(new Size(layout.TabWidth, availableSize.Height));
        }

        return new Size(layout.View + Behind.Sum(child => child.DesiredSize.Width), InternalChildren.Cast<UIElement>().Select(child => child.DesiredSize.Height).DefaultIfEmpty().Max());
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var tabs = Tabs;
        _layout = LayOut(finalSize.Width);
        if (tabs.Find(tab => tab.IsSelected) is { } chosen && _shown != (chosen, finalSize.Width))
        {
            _offset = _layout.Showing(tabs.IndexOf(chosen), _offset);
            _shown = (chosen, finalSize.Width);
        }

        _offset = _layout.Within(_offset);
        for (var index = 0; index < tabs.Count; index++)
        {
            var (left, right) = _layout.Place(index, _offset);
            tabs[index].Arrange(new Rect(left, 0, right - left, finalSize.Height));
            tabs[index].OpacityMask = _layout.IsCut(right - left) ? FadingUpTo(right - left) : null;
        }

        var behind = _layout.View;
        foreach (var child in Behind)
        {
            child.Arrange(new Rect(behind, 0, child.DesiredSize.Width, finalSize.Height));
            behind += child.DesiredSize.Width;
        }

        return finalSize;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_layout is not null && !e.Handled)
        {
            e.Handled = ScrollTo(_layout.Within(_offset - (e.Delta / (double)Mouse.MouseWheelDeltaForOneLine * _layout.TabWidth)));
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var tabs = Tabs;
        var here = e.OriginalSource is TabHeader tab ? tabs.IndexOf(tab) : -1;
        var there = e.Key switch
        {
            Key.Left => here - 1,
            Key.Right => here + 1,
            Key.Home => 0,
            Key.End => tabs.Count - 1,
            _ => -1,
        };
        if (!e.Handled && here >= 0 && there >= 0 && there < tabs.Count)
        {
            tabs[there].Focus();
            e.Handled = true;
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// <summary>A tab that is not seen whole fades away: no word of it is cut hard, and one sees that there are more.</summary>
    private static LinearGradientBrush FadingUpTo(double end) =>
        new(new Color { ScA = 1 }, default, new Point(Math.Max(end - Fading, 0), 0), new Point(end, 0)) { MappingMode = BrushMappingMode.Absolute };

    private TabStripLayout LayOut(double width)
    {
        var tabs = Tabs;
        return new TabStripLayout(
            width, Behind.Sum(child => child.DesiredSize.Width), tabs.Count, tabs.FindIndex(tab => tab.IsSelected), VisualTreeHelper.GetDpi(this).DpiScaleX);
    }

    /// <summary>WPF asks for it whenever the keyboard comes to something in here, also to the cross of a tab.</summary>
    private void OnRequestBringIntoView(object sender, RequestBringIntoViewEventArgs e)
    {
        var tab = Tabs.FindIndex(tab => e.TargetObject is Visual target && (target == tab || tab.IsAncestorOf(target)));
        if (_layout is not null && tab >= 0)
        {
            ScrollTo(_layout.Showing(tab, _offset));
            e.Handled = true;
        }
    }

    private bool ScrollTo(double offset)
    {
        if (offset == _offset)
        {
            return false;
        }

        _offset = offset;
        InvalidateArrange();
        return true;
    }

    private sealed class Peer(TabStripPanel strip) : FrameworkElementAutomationPeer(strip), ISelectionProvider
    {
        public bool CanSelectMultiple => false;

        public bool IsSelectionRequired => false;

        public IRawElementProviderSimple[] GetSelection() =>
            strip.Tabs.Find(tab => tab.IsSelected) is { } chosen ? [ProviderFromPeer(CreatePeerForElement(chosen))] : [];

        public override object? GetPattern(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.Selection ? this : base.GetPattern(patternInterface);

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Tab;

        protected override string GetClassNameCore() => nameof(TabStripPanel);

        protected override string GetNameCore() => base.GetNameCore() is { Length: > 0 } name ? name : LookTexts.Tabs;
    }
}

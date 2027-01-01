using System.Reflection;
using System.Windows;
using System.Windows.Input;

namespace Otomasyon.Desktop.Tests.Shell;

/// <summary>Where the keyboard comes to with Tab. WPF finds that out without moving it, but keeps it to itself: so it is asked by reflection.</summary>
internal static class TabOrder
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic;

    private static readonly MethodInfo Next = typeof(KeyboardNavigation).GetMethod("GetNextTab", Hidden)!;
    private static readonly MethodInfo Previous = typeof(KeyboardNavigation).GetMethod("GetPrevTab", Hidden)!;
    private static readonly MethodInfo Container = typeof(KeyboardNavigation).GetMethod("GetGroupParent", Hidden, [typeof(DependencyObject), typeof(bool)])!;

    /// <summary>Everything in a view that Tab comes to, from the first on.</summary>
    public static List<UIElement> In(FrameworkElement view)
    {
        var navigation = Navigation();
        List<UIElement> stops = [];
        for (var at = Next.Invoke(navigation, [null, view, true]); at is UIElement stop && !stops.Contains(stop);
            at = Next.Invoke(navigation, [stop, Container.Invoke(navigation, [stop, true]), false]))
        {
            stops.Add(stop);
        }

        return stops;
    }

    /// <summary>Where Shift+Tab leads from here.</summary>
    public static UIElement? Before(UIElement element) => Previous.Invoke(Navigation(), [element, null, false]) as UIElement;

    private static object Navigation()
    {
        var navigation = typeof(KeyboardNavigation).GetProperty("Current", Hidden)!.GetValue(null)!;
        typeof(KeyboardNavigation).GetField("_navigationProperty", Hidden)!.SetValue(navigation, KeyboardNavigation.TabNavigationProperty);
        return navigation;
    }
}

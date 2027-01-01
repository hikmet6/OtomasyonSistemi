using System.Reflection;
using System.Windows;

namespace Otomasyon.Desktop.Tests;

/// <summary>A window for elements that stand in none. It is never opened, and somebody works in it or not as the test says.</summary>
internal static class StandInWindow
{
    private const BindingFlags Hidden = BindingFlags.Static | BindingFlags.NonPublic;

    /// <param name="root">What has no parent: everything in it finds itself in the window.</param>
    public static void Around(FrameworkElement root, bool isActive)
    {
        var window = new Window();
        window.SetValue((DependencyPropertyKey)typeof(Window).GetField("IsActivePropertyKey", Hidden)!.GetValue(null)!, isActive);
        root.SetValue((DependencyProperty)typeof(Window).GetField("IWindowServiceProperty", Hidden)!.GetValue(null)!, window);
        Assert.Same(window, Window.GetWindow(root));
    }
}

using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace Otomasyon.Desktop.Look;

/// <summary>
/// How far a row of a tree is moved in. WPF moves the whole item in with everything below it, so its ground under the mouse would begin in the
/// middle of the panel; here the row stays as wide as the tree and only what is written on it moves.
/// </summary>
public sealed class TreeIndent : IValueConverter
{
    private const double PerLevel = 14;

    public static TreeIndent Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var level = 0;
        for (var above = value as DependencyObject; above is TreeViewItem; above = ItemsControl.ItemsControlFromItemContainer(above))
        {
            level++;
        }

        return new Thickness(Math.Max(level - 1, 0) * PerLevel, 0, 0, 0);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

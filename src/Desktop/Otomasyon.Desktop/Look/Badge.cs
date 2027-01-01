using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace Otomasyon.Desktop.Look;

/// <summary>
/// How much is waiting, as a number in a small pill. It is not there at all for zero and for a number nobody knows; above 99 it says "99+". A screen
/// reader does not find it: what it stands on says the number with its own name.
/// </summary>
public sealed class Badge : Control
{
    public static readonly DependencyProperty CountProperty = DependencyProperty.Register(
        nameof(Count), typeof(int?), typeof(Badge), new PropertyMetadata(null, (badge, e) => badge.SetValue(TextKey, Write((int?)e.NewValue))));

    private static readonly DependencyPropertyKey TextKey = DependencyProperty.RegisterReadOnly(nameof(Text), typeof(string), typeof(Badge), new PropertyMetadata());

    public static readonly DependencyProperty TextProperty = TextKey.DependencyProperty;

    public int? Count
    {
        get => (int?)GetValue(CountProperty);
        set => SetValue(CountProperty, value);
    }

    /// <summary>What stands in the pill, or null when there is none.</summary>
    public string? Text => (string?)GetValue(TextProperty);

    private static string? Write(int? count) => count switch
    {
        null or <= 0 => null,
        > 99 => "99+",
        _ => count.Value.ToString(CultureInfo.InvariantCulture),
    };
}

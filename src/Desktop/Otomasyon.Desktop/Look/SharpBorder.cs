using System.Windows;
using System.Windows.Controls;

namespace Otomasyon.Desktop.Look;

/// <summary>
/// A border whose line is as sharp on the screen it comes to as on the one it comes from. WPF's own keeps the pen it has drawn with first, and what is
/// one pixel at 100 % is one and a half at 150 %. For everything that has a line; where there is only a ground, a Border does.
/// </summary>
public sealed class SharpBorder : Border
{
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);

        // It lets go of the pen only when its thickness changes: to none, and back to what was asked for.
        SetCurrentValue(BorderThicknessProperty, default(Thickness));
        InvalidateProperty(BorderThicknessProperty);
    }
}

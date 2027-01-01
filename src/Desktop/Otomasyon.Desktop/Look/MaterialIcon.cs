using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace Otomasyon.Desktop.Look;

/// <summary>
/// One of MudBlazor's Material icons (<c>Icons.Material.Filled.Search</c>, <c>Icons.Material.TwoTone.Search</c>) in the colour of the text around
/// it. It is as large as its Width, or 24. To a screen reader it does not exist: the word beside it, or the name of the button it stands on, says it.
/// </summary>
public sealed class MaterialIcon : FrameworkElement
{
    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(
        nameof(Icon), typeof(string), typeof(MaterialIcon), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The property of the text itself, which elements inherit from the ones around them.</summary>
    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(typeof(MaterialIcon));

    public string? Icon
    {
        get => (string?)GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public Brush Foreground
    {
        get => (Brush)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var side = Math.Min(double.IsNaN(Width) ? IconText.Field : Width, Math.Min(availableSize.Width, availableSize.Height));
        return new Size(side, side);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var side = Math.Min(RenderSize.Width, RenderSize.Height);
        if (string.IsNullOrEmpty(Icon) || side <= 0)
        {
            return;
        }

        // In the middle, but from a whole pixel on: half a pixel blurs every upright and every level edge.
        var scale = VisualTreeHelper.GetDpi(this);
        var left = Math.Round((RenderSize.Width - side) / 2 * scale.DpiScaleX) / scale.DpiScaleX;
        var top = Math.Round((RenderSize.Height - side) / 2 * scale.DpiScaleY) / scale.DpiScaleY;

        drawingContext.PushTransform(new MatrixTransform(side / IconText.Field, 0, 0, side / IconText.Field, left, top));
        foreach (var shape in IconText.Read(Icon))
        {
            drawingContext.PushOpacity(shape.Opacity);
            drawingContext.DrawGeometry(Foreground, null, shape.Outline);
            drawingContext.Pop();
        }

        drawingContext.Pop();
    }
}

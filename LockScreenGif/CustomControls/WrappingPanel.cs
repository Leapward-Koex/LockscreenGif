using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace LockscreenGif.CustomControls;

/// <summary>Arranges controls in reading order, starting a new row when their measured widths do not fit.</summary>
public sealed class WrappingPanel : Panel
{
    public static readonly DependencyProperty SpacingProperty = DependencyProperty.Register(
        nameof(Spacing),
        typeof(double),
        typeof(WrappingPanel),
        new PropertyMetadata(8d, (sender, _) => ((WrappingPanel)sender).InvalidateMeasure())
    );

    public double Spacing
    {
        get => (double)GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize) => LayoutRows(availableSize.Width, false);

    protected override Size ArrangeOverride(Size finalSize)
    {
        LayoutRows(finalSize.Width, true);
        return finalSize;
    }

    private Size LayoutRows(double width, bool arrange)
    {
        double x = 0,
            y = 0,
            rowHeight = 0,
            usedWidth = 0;
        foreach (var child in Children)
        {
            if (child.Visibility == Visibility.Collapsed)
            {
                continue;
            }
            if (!arrange)
            {
                // A single long label can still wrap within the available line.
                child.Measure(new Size(width, double.PositiveInfinity));
            }
            var size = child.DesiredSize;
            var itemWidth = Math.Min(width, size.Width);
            if (x > 0 && x + Spacing + itemWidth > width)
            {
                y += rowHeight + Spacing;
                x = rowHeight = 0;
            }
            if (x > 0)
            {
                x += Spacing;
            }
            if (arrange)
            {
                child.Arrange(new Rect(x, y, itemWidth, size.Height));
            }
            x += itemWidth;
            usedWidth = Math.Max(usedWidth, x);
            rowHeight = Math.Max(rowHeight, size.Height);
        }
        return new Size(usedWidth, y + rowHeight);
    }
}

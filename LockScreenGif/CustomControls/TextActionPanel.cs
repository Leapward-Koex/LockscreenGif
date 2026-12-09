using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace LockscreenGif.CustomControls;

/// <summary>Pairs descriptive text with an action, placing the action below if either would be crowded.</summary>
public sealed class TextActionPanel : Panel
{
    private const double Gap = 12;

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count != 2)
        {
            return default;
        }
        var width = availableSize.Width;
        var description = Children[0];
        var action = Children[1];
        action.Measure(new Size(width, double.PositiveInfinity));
        var actionSize = action.DesiredSize;
        var stacked = ShouldStack(width, actionSize.Width);
        description.Measure(new Size(stacked ? width : Math.Max(0, width - actionSize.Width - Gap), double.PositiveInfinity));
        var textSize = description.DesiredSize;
        var usedWidth = stacked ? Math.Max(textSize.Width, actionSize.Width) : textSize.Width + Gap + actionSize.Width;
        var height = stacked ? textSize.Height + Gap + actionSize.Height : Math.Max(textSize.Height, actionSize.Height);
        // Preserve the width used to choose a row or column, even inside a left-aligned parent.
        return new Size(double.IsFinite(width) ? width : usedWidth, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count == 2)
        {
            var description = Children[0];
            var action = Children[1];
            var actionSize = action.DesiredSize;
            var width = finalSize.Width;
            if (ShouldStack(width, actionSize.Width))
            {
                var textHeight = description.DesiredSize.Height;
                description.Arrange(new Rect(0, 0, width, textHeight));
                action.Arrange(new Rect(0, textHeight + Gap, Math.Min(width, actionSize.Width), actionSize.Height));
            }
            else
            {
                description.Arrange(new Rect(0, 0, Math.Max(0, width - Gap - actionSize.Width), finalSize.Height));
                action.Arrange(
                    new Rect(width - actionSize.Width, (finalSize.Height - actionSize.Height) / 2, actionSize.Width, actionSize.Height)
                );
            }
        }
        return finalSize;
    }

    private static bool ShouldStack(double width, double actionWidth) => width - actionWidth - Gap < Math.Max(210, width / 2);
}

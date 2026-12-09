using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace LockscreenGif.CustomControls;

/// <summary>Keeps a scrollable work area between fixed, independently scrollable header/footer regions.</summary>
public sealed class PageRegionsGrid : Grid
{
    protected override Size MeasureOverride(Size availableSize)
    {
        // Ordinary header and footer content keeps its natural height. A large translation can scroll
        // inside its own region without ever squeezing the primary controls off the page.
        var limit = availableSize.Height / 3;
        foreach (var child in Children)
        {
            if (child is ScrollViewer viewer && RowDefinitions[GetRow(viewer)].Height.IsAuto && viewer.MaxHeight != limit)
            {
                viewer.MaxHeight = limit;
            }
        }
        return base.MeasureOverride(availableSize);
    }
}

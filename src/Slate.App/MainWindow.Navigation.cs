using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Slate.Core;

namespace Slate.App;

public partial class MainWindow
{
    private bool syncingNavigation;
    private ScrollBar? draggingScrollBar;

    private void UpdateNavigation()
    {
        if (Surface.Page is null || Surface.ActualWidth <= 0 || Surface.ActualHeight <= 0) return;
        var bounds = BoardRenderer.ContentBounds(CurrentPage);
        var center = Surface.ViewCenter;
        var horizontal = CanvasScrollRange.Create(bounds.X, bounds.Right, center.X, Surface.ActualWidth / Surface.Zoom, Surface.Zoom);
        var vertical = CanvasScrollRange.Create(bounds.Y, bounds.Bottom, center.Y, Surface.ActualHeight / Surface.Zoom, Surface.Zoom);
        syncingNavigation = true;
        SetScrollRange(HorizontalCanvasScroll, horizontal);
        SetScrollRange(VerticalCanvasScroll, vertical);
        syncingNavigation = false;
    }

    private void SetScrollRange(ScrollBar bar, CanvasScrollRange range)
    {
        if (draggingScrollBar == bar) return;
        // Reset the value before bounds when jumping across distant parts of a board;
        // WPF will coerce it again after the final range has been installed.
        bar.Minimum = Math.Min(bar.Minimum, range.Minimum);
        bar.Maximum = Math.Max(bar.Maximum, range.Maximum);
        bar.Value = range.Value;
        bar.Minimum = range.Minimum; bar.Maximum = range.Maximum;
        bar.ViewportSize = range.ViewportSize;
        bar.SmallChange = range.SmallChange; bar.LargeChange = range.LargeChange;
    }

    private void CanvasScroll_Scroll(object sender, ScrollEventArgs e)
    {
        if (!ready || syncingNavigation || sender is not ScrollBar bar || Surface.Page is null) return;
        EndOpacityEdit();
        if (e.ScrollEventType == ScrollEventType.EndScroll)
        {
            draggingScrollBar = null; UpdateNavigation(); return;
        }
        draggingScrollBar = e.ScrollEventType == ScrollEventType.ThumbTrack ? bar : null;
        if (bar == HorizontalCanvasScroll) Surface.SetViewCenter(x: e.NewValue);
        else Surface.SetViewCenter(y: e.NewValue);
    }
}

namespace Slate.Core;

// Scrollbars describe the nearby workspace and existing drawing. Their range grows
// as the camera moves, so the controls never impose an edge on the infinite canvas.
public readonly record struct CanvasScrollRange(double Minimum, double Maximum, double Value, double ViewportSize, double SmallChange, double LargeChange)
{
    public static CanvasScrollRange Create(double contentStart, double contentEnd, double center, double viewportWorldSize, double zoom)
    {
        var span = Math.Max(1, viewportWorldSize);
        var minimum = Math.Min(contentStart, center - span / 2) - span * 2;
        var maximum = Math.Max(contentEnd, center + span / 2) + span * 2;
        return new(minimum, maximum, center, span, 40 / zoom, span * .9);
    }
}

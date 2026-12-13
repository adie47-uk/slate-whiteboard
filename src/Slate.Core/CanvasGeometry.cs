namespace Slate.Core;

public readonly record struct CanvasPoint(double X, double Y);

public readonly record struct CanvasRect(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public double CenterX => X + Width / 2;
    public double CenterY => Y + Height / 2;
    public CanvasRect Inflate(double padding) => new(X - padding, Y - padding, Width + padding * 2, Height + padding * 2);
    public bool Intersects(CanvasRect other) => X <= other.Right && Right >= other.X && Y <= other.Bottom && Bottom >= other.Y;
    public bool Contains(CanvasRect other) => X <= other.X && Y <= other.Y && Right >= other.Right && Bottom >= other.Bottom;
    public CanvasRect Union(CanvasRect other)
    {
        var left = Math.Min(X, other.X); var top = Math.Min(Y, other.Y);
        return new(left, top, Math.Max(Right, other.Right) - left, Math.Max(Bottom, other.Bottom) - top);
    }
}

// The camera, rather than a large WPF element or bitmap, provides canvas navigation.
public sealed class CanvasView
{
    public const double MinZoom = 1e-9;
    public const double MaxZoom = 8;
    public double CenterX { get; set; }
    public double CenterY { get; set; }
    public double Zoom { get; set; } = 1;
    public bool IsSet { get; set; }
    public CanvasPoint ToWorld(double x, double y, double viewportWidth, double viewportHeight)
        => new(CenterX + (x - viewportWidth / 2) / Zoom, CenterY + (y - viewportHeight / 2) / Zoom);
    public CanvasPoint ToScreen(double x, double y, double viewportWidth, double viewportHeight)
        => new((x - CenterX) * Zoom + viewportWidth / 2, (y - CenterY) * Zoom + viewportHeight / 2);
    public CanvasRect VisibleBounds(double width, double height)
        => new(CenterX - width / Zoom / 2, CenterY - height / Zoom / 2, width / Zoom, height / Zoom);
    public void Pan(double screenDx, double screenDy)
    {
        CenterX -= screenDx / Zoom; CenterY -= screenDy / Zoom; IsSet = true;
    }
    public void ZoomAt(double zoom, double x, double y, double width, double height)
    {
        var anchor = ToWorld(x, y, width, height);
        Zoom = Math.Clamp(zoom, MinZoom, MaxZoom);
        CenterX = anchor.X - (x - width / 2) / Zoom;
        CenterY = anchor.Y - (y - height / 2) / Zoom;
        IsSet = true;
    }
    public void Fit(CanvasRect bounds, double width, double height)
    {
        CenterX = bounds.CenterX; CenterY = bounds.CenterY;
        Zoom = Math.Clamp(Math.Min(Math.Max(1, width - 100) / Math.Max(1, bounds.Width), Math.Max(1, height - 100) / Math.Max(1, bounds.Height)), MinZoom, 1);
        IsSet = true;
    }
}

public readonly record struct ExportLayout(CanvasRect Content, double PageWidth, double PageHeight, double Scale, double OffsetX, double OffsetY)
{
    public CanvasPoint Map(double x, double y) => new((x - Content.X) * Scale + OffsetX, (y - Content.Y) * Scale + OffsetY);
}

public static class CanvasGeometry
{
    public static CanvasRect ItemBounds(BoardItem item)
    {
        CanvasRect bounds;
        if (item.Kind == ItemKind.Ink && item.Points.Count > 0)
        {
            var x = item.Points.Min(p => p.X); var y = item.Points.Min(p => p.Y);
            bounds = new(x, y, Math.Max(1, item.Points.Max(p => p.X) - x), Math.Max(1, item.Points.Max(p => p.Y) - y));
        }
        else
        {
            bounds = new(Math.Min(item.X, item.X + item.Width), Math.Min(item.Y, item.Y + item.Height), Math.Max(1, Math.Abs(item.Width)), Math.Max(1, Math.Abs(item.Height)));
            if (item.Kind == ItemKind.Arrow)
            {
                var angle = Math.Atan2(item.Height, item.Width); var size = Math.Max(12, item.Thickness * 4);
                foreach (var direction in new[] { angle - .48, angle + .48 })
                {
                    var x = item.X + item.Width - size * Math.Cos(direction); var y = item.Y + item.Height - size * Math.Sin(direction);
                    bounds = bounds.Union(new(x, y, 1, 1));
                }
            }
        }
        // Include round caps, pressure width, and curved-ink overshoot in export/culling bounds.
        return item.Kind is ItemKind.Image or ItemKind.Text ? bounds : bounds.Inflate(item.Thickness * 2 + 2);
    }

    public static CanvasRect ContentBounds(BoardPage page, double padding = 32)
    {
        if (page.Items.Count == 0) return new(-320, -240, 640, 480);
        var bounds = ItemBounds(page.Items[0]);
        foreach (var item in page.Items.Skip(1)) bounds = bounds.Union(ItemBounds(item));
        return bounds.Inflate(padding);
    }

    public static ExportLayout FitForExport(BoardPage page, double margin = 24, CanvasRect? bounds = null)
    {
        var content = bounds ?? ContentBounds(page);
        var scale = Math.Min((page.Width - margin * 2) / Math.Max(1, content.Width), (page.Height - margin * 2) / Math.Max(1, content.Height));
        return new(content, page.Width, page.Height, scale, (page.Width - content.Width * scale) / 2, (page.Height - content.Height * scale) / 2);
    }
}

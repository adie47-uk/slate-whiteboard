using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Slate.Core;

namespace Slate.App;

public static class BoardRenderer
{
    private static readonly ConditionalWeakTable<BoardItem, BitmapSource> images = new();
    private sealed record InkGeometry(Stroke? Stroke, CanvasRect Bounds);
    private static readonly ConditionalWeakTable<BoardItem, InkGeometry> strokes = new();
    public static Brush Brush(string color, double opacity = 1) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)) { Opacity = opacity };
    public static Rect Bounds(BoardItem item)
    {
        if (item.Kind == ItemKind.Ink && item.Points.Count > 0)
        {
            var minX = item.Points.Min(p => p.X); var minY = item.Points.Min(p => p.Y);
            var maxX = item.Points.Max(p => p.X); var maxY = item.Points.Max(p => p.Y);
            return new Rect(minX - item.Thickness / 2, minY - item.Thickness / 2, Math.Max(1, maxX - minX) + item.Thickness, Math.Max(1, maxY - minY) + item.Thickness);
        }
        return new Rect(new Point(item.X, item.Y), new Point(item.X + item.Width, item.Y + item.Height));
    }

    public static Stroke MakeStroke(BoardItem item, int? count = null)
    {
        var origin = item.Points[0];
        var points = new StylusPointCollection(item.Points.Take(count ?? item.Points.Count).Select(p => new StylusPoint(p.X - origin.X, p.Y - origin.Y, p.Pressure)));
        return new Stroke(points, new DrawingAttributes
        {
            Color = (Color)ColorConverter.ConvertFromString(item.Color), Width = item.Thickness, Height = item.Thickness,
            // Re-fitting the entire growing stroke moves ink already drawn (and can
            // bow straight sides of a freehand box). Keep the sampled path stable.
            IsHighlighter = item.Highlighter, FitToCurve = false, IgnorePressure = item.Highlighter,
            StylusTip = item.Highlighter ? StylusTip.Rectangle : StylusTip.Ellipse
        });
    }

    public static void InvalidateInk(BoardItem item) => strokes.Remove(item);
    private static InkGeometry GetInk(BoardItem item) => strokes.GetValue(item, i =>
    {
        var bounds = CanvasGeometry.ItemBounds(i);
        // Native StylusPoint coordinates have a finite range. Very long world-space
        // strokes use a regular WPF path; the camera and model keep double coordinates.
        if (bounds.Width > 40_000_000 || bounds.Height > 40_000_000) return new(null, bounds);
        var stroke = MakeStroke(i); var r = stroke.GetBounds(); var origin = i.Points[0];
        return new(stroke, new(r.X + origin.X, r.Y + origin.Y, Math.Max(1, r.Width), Math.Max(1, r.Height)));
    });
    public static CanvasRect RenderBounds(BoardItem item)
    {
        if (item.Kind != ItemKind.Ink) return CanvasGeometry.ItemBounds(item);
        return GetInk(item).Bounds;
    }
    public static CanvasRect ContentBounds(BoardPage page)
    {
        if (page.Items.Count == 0) return CanvasGeometry.ContentBounds(page);
        var bounds = RenderBounds(page.Items[0]);
        foreach (var item in page.Items.Skip(1)) bounds = bounds.Union(RenderBounds(item));
        return bounds.Inflate(32);
    }
    public static bool Hit(BoardItem item, Point point, double tolerance = 6)
    {
        var r = RenderBounds(item); var bounds = new Rect(r.X, r.Y, r.Width, r.Height); bounds.Inflate(tolerance, tolerance);
        if (!bounds.Contains(point)) return false;
        if (item.Kind == ItemKind.Ink)
        {
            var origin = item.Points[0];
            var ink = GetInk(item);
            if (ink.Stroke is not null) return ink.Stroke.HitTest(new Point(point.X - origin.X, point.Y - origin.Y), tolerance * 2);
            for (var i = 1; i < item.Points.Count; i++)
            {
                var a = item.Points[i - 1]; var b = item.Points[i]; var dx = b.X - a.X; var dy = b.Y - a.Y;
                var length = double.Hypot(dx, dy);
                var t = length > 0 ? Math.Clamp(((point.X - a.X) * (dx / length) + (point.Y - a.Y) * (dy / length)) / length, 0, 1) : 0;
                if (double.Hypot(point.X - a.X - dx * t, point.Y - a.Y - dy * t) <= tolerance + item.Thickness / 2) return true;
            }
            return false;
        }
        return true;
    }

    public static void DrawPage(DrawingContext dc, BoardPage page, int? visibleItems = null, int? partialPoints = null, IReadOnlyList<BoardItem>? replayOrder = null)
    {
        var layout = CanvasGeometry.FitForExport(page, bounds: ContentBounds(page));
        DrawViewport(dc, page, page.Width, page.Height, layout.Content.X - layout.OffsetX / layout.Scale, layout.Content.Y - layout.OffsetY / layout.Scale, layout.Scale, visibleItems, partialPoints, replayOrder);
    }

    public static void DrawViewport(DrawingContext dc, BoardPage page, double width, double height, double originX, double originY, double zoom, int? visibleItems = null, int? partialPoints = null, IReadOnlyList<BoardItem>? replayOrder = null)
    {
        if (width <= 0 || height <= 0) return;
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, width, height)));
        dc.DrawRectangle(Brush(page.Background), null, new Rect(0, 0, width, height));
        DrawPattern(dc, page, width, height, originX, originY, zoom);
        var viewport = new CanvasRect(originX, originY, width / zoom, height / zoom);
        dc.PushTransform(new ScaleTransform(zoom, zoom));
        if (replayOrder is null)
        {
            foreach (var item in page.Items)
                if (RenderBounds(item).Intersects(viewport)) DrawItem(dc, item, null, originX, originY);
        }
        else
        {
            var count = Math.Min(visibleItems ?? replayOrder.Count, replayOrder.Count);
            var visible = replayOrder.Take(count).ToHashSet();
            var partial = count < replayOrder.Count ? replayOrder[count] : null;
            foreach (var item in page.Items)
            {
                if (!RenderBounds(item).Intersects(viewport)) continue;
                if (visible.Contains(item)) DrawItem(dc, item, null, originX, originY);
                else if (ReferenceEquals(item, partial) && partialPoints > 0 && item.Kind == ItemKind.Ink) DrawItem(dc, item, partialPoints, originX, originY);
            }
        }
        dc.Pop();
        dc.Pop();
    }

    private static void DrawPattern(DrawingContext dc, BoardPage page, double width, double height, double originX, double originY, double zoom)
    {
        if (page.Pattern == PagePattern.Plain) return;
        var dark = page.Background == "#202B3B";
        var brush = Brush(dark ? "#465267" : "#DCE3EB");
        var pen = new Pen(brush, .65);
        var gap = 24d;
        while (gap * zoom < 16) gap *= 5;
        var step = gap * zoom;
        var firstX = (Math.Ceiling(originX / gap) * gap - originX) * zoom;
        var firstY = (Math.Ceiling(originY / gap) * gap - originY) * zoom;
        if (page.Pattern == PagePattern.Dots)
        {
            for (var y = firstY; y < height; y += step)
                for (var x = firstX; x < width; x += step) dc.DrawEllipse(brush, null, new Point(x, y), .9, .9);
        }
        else
        {
            for (var y = firstY; y < height; y += step) dc.DrawLine(pen, new Point(0, y), new Point(width, y));
            if (page.Pattern == PagePattern.Grid)
                for (var x = firstX; x < width; x += step) dc.DrawLine(pen, new Point(x, 0), new Point(x, height));
        }
    }

    public static void DrawItem(DrawingContext dc, BoardItem item, int? partialPoints = null, double originX = 0, double originY = 0)
    {
        if (item.Kind == ItemKind.Ink)
        {
            if (item.Points.Count > 0)
            {
                var geometry = GetInk(item);
                if (geometry.Stroke is not null)
                {
                    var anchor = item.Points[0];
                    dc.PushTransform(new TranslateTransform(anchor.X - originX, anchor.Y - originY));
                    if (partialPoints.HasValue) MakeStroke(item, Math.Min(partialPoints.Value, item.Points.Count)).Draw(dc);
                    else geometry.Stroke.Draw(dc);
                    dc.Pop();
                }
                else DrawLongInk(dc, item, partialPoints, originX, originY);
            }
            return;
        }
        var pen = new Pen(Brush(item.Color), item.Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        var bounds = Bounds(item);
        bounds.Offset(-originX, -originY);
        var start = new Point(item.X - originX, item.Y - originY); var end = new Point(item.X + item.Width - originX, item.Y + item.Height - originY);
        switch (item.Kind)
        {
            case ItemKind.Line: dc.DrawLine(pen, start, end); break;
            case ItemKind.Arrow:
                dc.DrawLine(pen, start, end);
                var angle = Math.Atan2(item.Height, item.Width); var size = Math.Max(12, item.Thickness * 4);
                dc.DrawLine(pen, end, new Point(end.X - size * Math.Cos(angle - .48), end.Y - size * Math.Sin(angle - .48)));
                dc.DrawLine(pen, end, new Point(end.X - size * Math.Cos(angle + .48), end.Y - size * Math.Sin(angle + .48)));
                break;
            case ItemKind.Rectangle: dc.DrawRoundedRectangle(item.Filled ? Brush(item.FillColor ?? item.Color, item.FillOpacity) : null, pen, bounds, 3, 3); break;
            case ItemKind.Ellipse: dc.DrawEllipse(item.Filled ? Brush(item.FillColor ?? item.Color, item.FillOpacity) : null, pen, new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2), bounds.Width / 2, bounds.Height / 2); break;
            case ItemKind.Image:
                dc.DrawImage(images.GetValue(item, LoadImage), bounds); break;
            case ItemKind.Text:
                var text = new FormattedText(item.Text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), item.FontSize, Brush(item.Color), 1)
                { MaxTextWidth = Math.Max(1, Math.Abs(item.Width)), MaxTextHeight = Math.Max(1, Math.Abs(item.Height)), Trimming = TextTrimming.None };
                dc.DrawText(text, new Point(bounds.Left, bounds.Top)); break;
        }
    }

    private static void DrawLongInk(DrawingContext dc, BoardItem item, int? partialPoints, double originX, double originY)
    {
        var count = Math.Min(partialPoints ?? item.Points.Count, item.Points.Count);
        if (count == 0) return;
        var brush = Brush(item.Color, item.Highlighter ? .4 : 1);
        if (count == 1)
        {
            dc.DrawEllipse(brush, null, new Point(item.Points[0].X - originX, item.Points[0].Y - originY), item.Thickness / 2, item.Thickness / 2);
            return;
        }
        if (item.Highlighter)
        {
            var path = new StreamGeometry();
            using (var context = path.Open())
            {
                context.BeginFigure(new Point(item.Points[0].X - originX, item.Points[0].Y - originY), false, false);
                for (var i = 1; i < count; i++) context.LineTo(new Point(item.Points[i].X - originX, item.Points[i].Y - originY), true, false);
            }
            dc.DrawGeometry(null, new Pen(brush, item.Thickness) { StartLineCap = PenLineCap.Square, EndLineCap = PenLineCap.Square }, path);
        }
        else
        {
            for (var i = 1; i < count; i++)
            {
                var a = item.Points[i - 1]; var b = item.Points[i];
                var pen = new Pen(brush, item.Thickness * Math.Max(.1, a.Pressure + b.Pressure)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                dc.DrawLine(pen, new Point(a.X - originX, a.Y - originY), new Point(b.X - originX, b.Y - originY));
            }
        }
    }

    private static BitmapSource LoadImage(BoardItem item)
    {
        using var stream = new MemoryStream(Convert.FromBase64String(item.ImageData!));
        return DecodeImage(stream);
    }

    public static BitmapSource DecodeImage(Stream stream)
    {
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
        var width = decoder.Frames[0].PixelWidth; var height = decoder.Frames[0].PixelHeight;
        if (width <= 0 || height <= 0 || width > 100000 || height > 100000) throw new InvalidDataException("Unsupported image dimensions.");
        stream.Position = 0;
        var bitmap = new BitmapImage(); bitmap.BeginInit(); bitmap.CacheOption = BitmapCacheOption.OnLoad;
        if (width >= height) bitmap.DecodePixelWidth = Math.Min(2400, width); else bitmap.DecodePixelHeight = Math.Min(2400, height);
        bitmap.StreamSource = stream; bitmap.EndInit(); bitmap.Freeze(); return bitmap;
    }

    public static BitmapSource Rasterize(BoardPage page, double scale = 2)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) DrawPage(dc, page);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(page.Width * scale), (int)Math.Ceiling(page.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(visual); bitmap.Freeze(); return bitmap;
    }

    public static RasterPage PdfPage(BoardPage page)
    {
        var bitmap = new FormatConvertedBitmap(Rasterize(page), PixelFormats.Rgb24, null, 0);
        var stride = bitmap.PixelWidth * 3;
        var rgb = new byte[stride * bitmap.PixelHeight]; bitmap.CopyPixels(rgb, stride, 0);
        return new RasterPage(page.Width * .75, page.Height * .75, bitmap.PixelWidth, bitmap.PixelHeight, rgb);
    }
}

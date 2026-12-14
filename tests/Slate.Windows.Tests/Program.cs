using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Slate.App;
using Slate.Core;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        var application = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown }; application.InitializeComponent();
        var failures = 0;
        void Assert(bool value, string message) { if (!value) throw new Exception(message); }
        void Test(string name, Action action)
        {
            try { action(); Console.WriteLine("PASS " + name); }
            catch (Exception error) { failures++; Console.WriteLine("FAIL " + name + ": " + error); }
        }
        Test("Native window XAML and theme resources initialize", () =>
        {
            var window = new MainWindow(null);
            Assert(window.FindName("Surface") is BoardSurface, "Native drawing surface missing.");
            Assert(window.FindName("ReplayStrip") is FrameworkElement, "Replay controls missing.");
            Assert(window.FindName("FillOpacitySlider") is Slider, "Fill opacity control missing.");
            Assert(window.FindName("FillColorButton") is Button, "Fill colour control missing.");
            Assert(window.FindName("HorizontalCanvasScroll") is ScrollBar && window.FindName("VerticalCanvasScroll") is ScrollBar, "Canvas scrollbars missing.");
            Assert(window.FindName("NavigationHint") is FrameworkElement { Visibility: Visibility.Visible }, "Persistent navigation instructions missing.");
            Assert(window.Icon is not null, "Embedded icon did not load.");
            window.Close();
        });
        Test("Native stroke preserves pen pressure and highlighter attributes", () =>
        {
            var item = new BoardItem { Kind = ItemKind.Ink, Highlighter = true, Thickness = 15, Points = [new(10, 10, .2f), new(100, 70, .9f)] };
            var stroke = BoardRenderer.MakeStroke(item);
            Assert(stroke.DrawingAttributes.IsHighlighter && stroke.DrawingAttributes.Width == 15, "Highlighter settings lost.");
            Assert(Math.Abs(stroke.StylusPoints[1].PressureFactor - .9f) < .01, "Pressure lost.");
        });
        Test("Continuing a freehand box never bends its existing straight side", () =>
        {
            var item = new BoardItem { Kind = ItemKind.Ink, Thickness = 4, Points =
                [new(80, 80), new(80, 120), new(80, 180), new(180, 180), new(300, 180), new(460, 180)] };
            var before = RenderInk(item);
            // Continue upwards and back across the top, as in the reported recording.
            item.Points.AddRange([new(460, 140), new(460, 80), new(350, 80), new(200, 80), new(80, 80)]);
            BoardRenderer.InvalidateInk(item);
            var after = RenderInk(item);
            for (var y = 165; y < 200; y++)
                for (var x = 110; x < 430; x++)
                {
                    var index = (y * 600 + x) * 4;
                    Assert(before.AsSpan(index, 4).SequenceEqual(after.AsSpan(index, 4)), "Earlier ink moved as the box continued.");
                }
            Assert(BoardRenderer.Hit(item, new Point(250, 180), 2), "The straight sampled side was displaced.");
            var page = new BoardPage { Items = [item] };
            var reopened = BoardJson.Decode(BoardJson.Encode(new BoardDocument { Pages = [page] })).Pages[0].Items[0];
            Assert(after.SequenceEqual(RenderInk(reopened)), "Saved ink changed when reopened.");
        });
        Test("Tablet coordinate mismatch cannot draw an off-screen line", () =>
        {
            var surface = PenSurface(out var page);
            var edits = 0; surface.Edited += () => edits++;
            // Driver packets are in tablet units, while GetPosition reports surface DIPs.
            surface.BeginPen(7, PenSamples.Read(new Point(200, 150), new StylusPointCollection { new StylusPoint(18000, 12000, .3f) }));
            surface.MovePen(7, PenSamples.Read(new Point(260, 190), new StylusPointCollection { new StylusPoint(25000, 16000, .7f) }));
            surface.EndPen(7, PenSamples.Read(new Point(300, 220), new StylusPointCollection { new StylusPoint(29000, 20000, .4f) }));
            Assert(page.Items.Count == 1 && edits == 1, "A pen contact did not form one edit.");
            var ink = page.Items[0];
            var expected = new[] { new Point(200, 150), new Point(260, 190), new Point(300, 220) };
            Assert(ink.Points.Count == expected.Length, "Unexpected tablet packet coordinates were retained.");
            for (var i = 0; i < expected.Length; i++)
            {
                var world = surface.ToCanvas(expected[i]);
                Assert(Math.Abs(ink.Points[i].X - world.X) < 1e-6 && Math.Abs(ink.Points[i].Y - world.Y) < 1e-6, "Tablet coordinates escaped the expected path after pan/zoom.");
            }
            Assert(Math.Abs(ink.Points[1].Pressure - .7f) < .01, "Fallback discarded tablet pressure.");
        });
        Test("Pen batches, taps, hover and separate contacts preserve stroke boundaries", () =>
        {
            var surface = PenSurface(out var page);
            surface.BeginPen(3, PenSamples.Read(new Point(120, 100), new StylusPointCollection { new StylusPoint(100, 100, .2f), new StylusPoint(120, 100, .4f) }));
            surface.MovePen(9, [new(new Point(500, 500), 1)]);
            surface.EndPen(9, []);
            surface.MovePen(3, [new(new Point(500, 500), 1)], inAir: true);
            surface.MovePen(3, PenSamples.Read(new Point(160, 100), new StylusPointCollection { new StylusPoint(140, 100, .6f), new StylusPoint(160, 100, .8f) }));
            surface.EndPen(3, PenSamples.Read(new Point(180, 100), new StylusPointCollection { new StylusPoint(180, 100, .5f) }));
            surface.MovePen(3, [new(new Point(550, 550), 1)]);
            surface.BeginPen(3, PenSamples.Read(new Point(250, 200), new StylusPointCollection { new StylusPoint(250, 200, .6f) }));
            surface.EndPen(3, PenSamples.Read(new Point(250, 200), new StylusPointCollection { new StylusPoint(250, 200, 0) }));
            Assert(page.Items.Count == 2 && page.Items[0].Points.Count == 5 && page.Items[1].Points.Count == 1, "Hover, another device or pen-up joined separate contacts.");
            var expectedEnd = surface.ToCanvas(new Point(180, 100));
            Assert(Math.Abs(page.Items[0].Points[^1].X - expectedEnd.X) < 1e-6, "Pen-up endpoint was omitted.");
            surface.BeginPen(3, [new(new Point(300, 300), .5f)]); surface.FinishGesture();
            surface.MovePen(3, [new(new Point(550, 550), 1)]); surface.EndPen(3, []);
            Assert(page.Items.Count == 3 && page.Items[2].Points.Count == 1, "An interrupted pen contact continued drawing.");
        });
        Test("Surface movement, duplication and deletion form undoable edits", () =>
        {
            var page = new BoardPage { Items = [new() { Kind = ItemKind.Ink, Points = [new(10, 10), new(30, 30)] }] };
            var document = new BoardDocument { Pages = [page] }; var history = new BoardHistory();
            var surface = new BoardSurface(); surface.SetPage(page);
            surface.EditStarted += () => history.Push(document);
            surface.SelectAll(); surface.Nudge(10, 20);
            Assert(page.Items[0].Points[0].X == 20 && page.Items[0].Points[0].Y == 30, "Ink points did not move.");
            surface.DuplicateSelected(); Assert(page.Items.Count == 2 && page.Items[0].Id != page.Items[1].Id, "Duplicate failed.");
            surface.DeleteSelected(); Assert(page.Items.Count == 1, "Delete failed.");
            var undone = history.Undo(document); Assert(undone.Pages[0].Items.Count == 2, "Undo delete failed.");
        });
        Test("Image decoding preserves small images without upscaling", () =>
        {
            var image = BitmapSource.Create(10, 20, 96, 96, PixelFormats.Rgb24, null, new byte[600], 30);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image));
            using var stream = new MemoryStream(); encoder.Save(stream); stream.Position = 0;
            var decoded = BoardRenderer.DecodeImage(stream);
            Assert(decoded.PixelWidth == 10 && decoded.PixelHeight == 20, "Small image was upscaled.");
        });
        Test("Lossless rendering survives a board save/reopen", () =>
        {
            var page = new BoardPage { Pattern = PagePattern.Grid, Items =
            [
                new() { Kind = ItemKind.Rectangle, X = 100, Y = 100, Width = 200, Height = 120, Filled = true, Color = "#386F64" },
                new() { Kind = ItemKind.Text, X = 120, Y = 140, Width = 200, Height = 100, Text = "Café — ideas ✓" },
                new() { Kind = ItemKind.Ink, Points = [new(30, 70, .2f), new(150, 120, .7f), new(300, 60, .5f)] }
            ] };
            var board = new BoardDocument { Pages = [page] };
            var path = Path.Combine(Path.GetTempPath(), "Slate-render-" + Guid.NewGuid() + ".slate");
            try
            {
                var before = BoardRenderer.Rasterize(page, .5); BoardStore.Save(path, board);
                var after = BoardRenderer.Rasterize(BoardStore.Load(path).Pages[0], .5);
                Assert(Pixels(before).SequenceEqual(Pixels(after)), "Rendering changed after reopening.");
            }
            finally { File.Delete(path); }
        });
        Test("Replay preserves the final visual stacking and never mutates the board", () =>
        {
            var older = new BoardItem { Kind = ItemKind.Rectangle, CreatedOrder = 1, X = 30, Y = 30, Width = 200, Height = 200, Color = "#3276CC", Filled = true };
            var newer = new BoardItem { Kind = ItemKind.Ellipse, CreatedOrder = 2, X = 70, Y = 70, Width = 200, Height = 200, Color = "#DE5F64", Filled = true };
            var page = new BoardPage { Items = [newer, older] }; var document = new BoardDocument { Pages = [page] };
            var before = BoardJson.Encode(document);
            var expected = BoardRenderer.Rasterize(page);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen()) BoardRenderer.DrawPage(dc, page, 2, 0, [older, newer]);
            var actual = new RenderTargetBitmap(expected.PixelWidth, expected.PixelHeight, 192, 192, PixelFormats.Pbgra32); actual.Render(visual);
            Assert(Pixels(actual).SequenceEqual(Pixels(expected)), "Final replay lost visual stacking.");
            Assert(before.SequenceEqual(BoardJson.Encode(document)), "Replay modified the board.");
        });
        Test("PDF raster pages use physical paper size and RGB pixel order", () =>
        {
            var page = new BoardPage { Background = "#1E8C64" };
            var pdf = BoardRenderer.PdfPage(page);
            Assert(Math.Abs(pdf.WidthPoints - 841.89) < .01, "Paper width is wrong.");
            Assert(pdf.Rgb.Take(3).SequenceEqual(new byte[] { 30, 140, 100 }), "RGB conversion is incorrect.");
            Assert(pdf.Rgb.Length == pdf.PixelWidth * pdf.PixelHeight * 3, "Raster stride is wrong.");
        });
        Test("Native ink renders and hit-tests billions of units from the origin", () =>
        {
            const double x = 1e10, y = -1e10;
            var item = new BoardItem { Kind = ItemKind.Ink, Points = [new(x - 100, y), new(x, y), new(x + 100, y)], Thickness = 8 };
            var page = new BoardPage { Items = [item] };
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen()) BoardRenderer.DrawViewport(dc, page, 1000, 700, x - 500, y - 350, 1);
            var bitmap = new RenderTargetBitmap(1000, 700, 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual);
            var pixels = Pixels(bitmap); var center = (350 * 1000 + 500) * 4;
            Assert(pixels[center] < 150, "Far-away ink did not render at the viewport center.");
            Assert(BoardRenderer.Hit(item, new Point(x, y)), "Far-away ink could not be selected or erased.");
        });
        Test("Infinite canvas navigation and replay preserve the stored editing view", () =>
        {
            var page = new BoardPage { View = new CanvasView { CenterX = -100000, CenterY = 200000, Zoom = .5, IsSet = true }, Items = [new() { Kind = ItemKind.Rectangle, X = -50000, Y = -60000, Width = 100, Height = 100 }] };
            var document = new BoardDocument { Pages = [page] };
            var surface = new BoardSurface(); surface.Measure(new Size(1000, 700)); surface.Arrange(new Rect(0, 0, 1000, 700)); surface.SetPage(page);
            var anchor = new Point(200, 150); var beforeZoom = surface.ToCanvas(anchor); surface.SetZoom(2, anchor);
            Assert((surface.ToCanvas(anchor) - beforeZoom).Length < 1e-6, "Zoom failed to preserve the cursor location.");
            surface.PanBy(500000, -700000);
            Assert(page.View.CenterX < -100000 && page.View.CenterY > 200000, "Pan stopped at the old page boundary.");
            var before = BoardJson.Encode(document);
            surface.Playback = true; surface.FrameReplay(); surface.PanBy(100, 200); surface.SetZoom(.25);
            surface.RestoreEditingView(); surface.Playback = false;
            Assert(before.SequenceEqual(BoardJson.Encode(document)), "Replay changed the stored canvas view.");
        });
        Test("Very long strokes beyond the native stylus range remain drawable", () =>
        {
            var item = new BoardItem { Kind = ItemKind.Ink, Points = [new(-1e9, 0), new(1e9, 0)], Thickness = 8 };
            var page = new BoardPage { Items = [item] };
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen()) BoardRenderer.DrawViewport(dc, page, 1000, 700, -500, -350, 1);
            var bitmap = new RenderTargetBitmap(1000, 700, 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual);
            var pixels = Pixels(bitmap); var center = (350 * 1000 + 500) * 4;
            Assert(pixels[center] < 150, "A very long stroke disappeared at the native stylus coordinate limit.");
            Assert(BoardRenderer.Hit(item, new Point(0, 0)), "A very long stroke could not be selected.");
        });
        Test("Export includes objects in all four distant quadrants on one fixed-size sheet", () =>
        {
            var color = new byte[] { 30, 140, 100 };
            var tile = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Rgb24, null, color, 3);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(tile));
            using var stream = new MemoryStream(); encoder.Save(stream);
            var data = Convert.ToBase64String(stream.ToArray());
            var page = new BoardPage();
            foreach (var (x, y) in new[] { (-1000000d, -1000000d), (1000000d, -1000000d), (-1000000d, 1000000d), (1000000d, 1000000d) })
                page.Items.Add(new() { Kind = ItemKind.Image, ImageData = data, X = x, Y = y, Width = 100000, Height = 100000 });
            var layout = CanvasGeometry.FitForExport(page); var raster = BoardRenderer.PdfPage(page);
            Assert(raster.PixelWidth < 2500 && raster.PixelHeight < 2500, "Export bitmap grew with the canvas dimensions.");
            foreach (var item in page.Items)
            {
                var center = layout.Map(item.X + item.Width / 2, item.Y + item.Height / 2);
                var index = ((int)(center.Y * 2) * raster.PixelWidth + (int)(center.X * 2)) * 3;
                Assert(raster.Rgb.AsSpan(index, 3).SequenceEqual(color), "A distant object was missing from the exported page.");
            }
        });
        Test("Filled shapes render independent colours and opaque, transparent and partial fills", () =>
        {
            foreach (var (opacity, expected) in new[] { (0d, new byte[] { 255, 255, 255 }), (.5, new byte[] { 255, 127, 127 }), (1d, new byte[] { 255, 0, 0 }) })
            {
                var item = new BoardItem { Kind = ItemKind.Rectangle, X = 100, Y = 100, Width = 200, Height = 200, Filled = true, Color = "#0000FF", FillColor = "#FF0000", FillOpacity = opacity };
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen()) BoardRenderer.DrawViewport(dc, new BoardPage { Items = [item] }, 500, 500, 0, 0, 1);
                var bitmap = new RenderTargetBitmap(500, 500, 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual);
                var rgb = new FormatConvertedBitmap(bitmap, PixelFormats.Rgb24, null, 0); var pixels = Pixels(rgb); var index = (200 * 500 + 200) * 3;
                for (var channel = 0; channel < 3; channel++) Assert(Math.Abs(pixels[index + channel] - expected[channel]) <= 1, "The fill colour or opacity is incorrect.");
            }
        });
        Test("Selected shape fill edits are grouped into one undo operation and leave other objects alone", () =>
        {
            var shape = new BoardItem { Kind = ItemKind.Ellipse, X = 100, Y = 100, Width = 120, Height = 150, Color = "#3276CC", FillColor = "#DE5F64", FillOpacity = 1, Filled = true };
            var text = new BoardItem { Kind = ItemKind.Text, X = 10, Y = 10, Width = 100, Height = 50, Text = "Keep me" };
            var page = new BoardPage { Items = [shape, text] }; var board = new BoardDocument { Pages = [page] }; var history = new BoardHistory();
            var surface = new BoardSurface(); surface.SetPage(page); surface.SelectAll(); surface.EditStarted += () => history.Push(board);
            surface.BeginStyleEdit(); surface.ApplyShapeFill(opacity: .8); surface.ApplyShapeFill(opacity: .5); surface.ApplyShapeFill(opacity: .2); surface.EndStyleEdit();
            Assert(shape.FillOpacity == .2 && shape.FillColor == "#DE5F64" && text.FillOpacity == .16 && text.FillColor is null, "Fill edits affected the wrong properties or object types.");
            var undone = history.Undo(board); Assert(undone.Pages[0].Items[0].FillOpacity == 1 && !history.CanUndo, "Slider movement created multiple undo operations.");
            surface.ApplyShapeOutline("#243247"); Assert(shape.FillColor == "#DE5F64", "Changing the outline changed the fill.");
        });
        Test("Scrollbar templates provide functional arrows and camera navigation", () =>
        {
            var surface = new BoardSurface(); var page = new BoardPage { View = new CanvasView { IsSet = true } }; surface.SetPage(page);
            foreach (var orientation in new[] { Orientation.Horizontal, Orientation.Vertical })
            {
                var bar = new ScrollBar { Orientation = orientation, Minimum = -1000, Maximum = 1000, SmallChange = 40, LargeChange = 400, ViewportSize = 800, Style = (Style)application.FindResource("CanvasScrollStyle") };
                var size = orientation == Orientation.Horizontal ? new Size(600, 22) : new Size(22, 500);
                bar.Measure(size); bar.Arrange(new Rect(new Point(), size));
                bar.ApplyTemplate();
                Assert(bar.Template.FindName("PART_Track", bar) is Track, "Scrollbar track missing.");
                bar.Scroll += (_, e) => { if (orientation == Orientation.Horizontal) surface.SetViewCenter(x: e.NewValue); else surface.SetViewCenter(y: e.NewValue); };
                var command = orientation == Orientation.Horizontal ? ScrollBar.LineRightCommand : ScrollBar.LineDownCommand;
                command.Execute(null, bar);
                Assert(orientation == Orientation.Horizontal ? page.View.CenterX == 40 : page.View.CenterY == 40, "An edge arrow did not move the camera.");
            }
        });
        Console.WriteLine(failures == 0 ? "All Windows rendering checks passed." : $"{failures} Windows checks failed.");
        application.Shutdown(); return failures == 0 ? 0 : 1;
    }

    private static BoardSurface PenSurface(out BoardPage page)
    {
        page = new BoardPage { View = new CanvasView { CenterX = 12000, CenterY = -9000, Zoom = 1.75, IsSet = true } };
        var surface = new BoardSurface(); surface.Measure(new Size(800, 600)); surface.Arrange(new Rect(0, 0, 800, 600)); surface.SetPage(page);
        return surface;
    }

    private static byte[] RenderInk(BoardItem item)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) BoardRenderer.DrawViewport(dc, new BoardPage { Items = [item] }, 600, 300, 0, 0, 1);
        var bitmap = new RenderTargetBitmap(600, 300, 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual);
        return Pixels(bitmap);
    }

    private static byte[] Pixels(BitmapSource image)
    {
        var stride = (image.PixelWidth * image.Format.BitsPerPixel + 7) / 8;
        var pixels = new byte[stride * image.PixelHeight]; image.CopyPixels(pixels, stride, 0); return pixels;
    }
}

using System.IO.Compression;
using System.Text;
using Slate.Core;

var output = args.FirstOrDefault() ?? Path.Combine(Path.GetTempPath(), "Slate-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(output);
var passed = 0; var failed = 0;
void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
void Test(string name, Action run)
{
    try { run(); passed++; Console.WriteLine("PASS " + name); }
    catch (Exception e) { failed++; Console.WriteLine("FAIL " + name + ": " + e.Message); }
}
void Reject(Action run)
{
    try { run(); } catch (Exception e) when (e is InvalidDataException or System.Text.Json.JsonException or ArgumentException) { return; }
    throw new Exception("Expected invalid data to be rejected.");
}
BoardDocument Example()
{
    var board = BoardDocument.Create(); board.Name = "My ideas — editable ✓";
    board.Pages[0].Pattern = PagePattern.Dots;
    board.Pages[0].Items.Add(new BoardItem { Kind = ItemKind.Ink, Points = [new(20, 30, .1f), new(60, 80, .85f), new(120, 60, .4f)] });
    board.Pages[0].Items.Add(new BoardItem { Kind = ItemKind.Arrow, X = 120, Y = 60, Width = 150, Height = 80, Color = "#3276CC" });
    board.Pages[0].Items.Add(new BoardItem { Kind = ItemKind.Rectangle, X = 300, Y = 150, Width = -100, Height = 90, Filled = true });
    board.Pages[0].Items.Add(new BoardItem { Kind = ItemKind.Text, X = 40, Y = 200, Width = 300, Height = 80, Text = "Café — 日本語\nKeep thinking" });
    board.Pages[0].Items.Add(new BoardItem { Kind = ItemKind.Image, X = 100, Y = 310, Width = 50, Height = 50, ImageData = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aX1sAAAAASUVORK5CYII=" });
    board.Pages.Add(new BoardPage { Name = "Second page", Width = 793.7, Height = 1122.52, Background = "#202B3B", Items = [new() { Kind = ItemKind.Ellipse, X = 100, Y = 100, Width = 120, Height = 120, Color = "#FFFFFF" }] });
    return board;
}

Test("All object types, page settings, image data and pressure survive save/reopen", () =>
{
    var board = Example(); var path = Path.Combine(output, "Roundtrip.slate"); BoardStore.Save(path, board);
    var opened = BoardStore.Load(path);
    Check(BoardJson.Encode(board).SequenceEqual(BoardJson.Encode(opened)), "Saved board differs after reopening.");
    Check(opened.Pages[0].Items[0].Points[1].Pressure == .85f, "Stylus pressure was lost.");
});
Test("A second autosave replaces the file without losing new edits", () =>
{
    var board = Example(); var path = Path.Combine(output, "Autosave.slate"); BoardStore.Save(path, board);
    board.Pages[0].Items[3].Text = "Changed after first save"; BoardStore.Save(path, board);
    Check(BoardStore.Load(path).Pages[0].Items[3].Text == "Changed after first save", "Latest edits are missing.");
    Check(!Directory.GetFiles(output, "*.tmp").Any(), "Temporary files leaked.");
});
Test("Interrupted writes preserve the previous board and clean up temporary files", () =>
{
    var path = Path.Combine(output, "Interrupted.slate"); BoardStore.Save(path, Example()); var before = File.ReadAllBytes(path);
    try { AtomicFile.Write(path, stream => { stream.Write(Encoding.UTF8.GetBytes("incomplete")); throw new IOException("Simulated disk failure"); }); }
    catch (IOException) { }
    Check(before.SequenceEqual(File.ReadAllBytes(path)), "The previous board was overwritten.");
    Check(!Directory.GetFiles(output, "*.tmp").Any(), "Temporary files leaked.");
});
Test("A rejected invalid save preserves the previous board", () =>
{
    var path = Path.Combine(output, "Valid.slate"); var board = Example(); BoardStore.Save(path, board); board.Pages.Clear();
    Reject(() => BoardStore.Save(path, board)); Check(BoardStore.Load(path).Pages.Count == 2, "The original board was lost.");
});
Test("Undo and redo restore mixed page, image and drawing edits", () =>
{
    var board = Example(); var original = BoardJson.Encode(board); var history = new BoardHistory(); history.Push(board);
    board.Pages.RemoveAt(1); board.Pages[0].Items.RemoveAt(4); var edited = BoardJson.Encode(board);
    board = history.Undo(board); Check(original.SequenceEqual(BoardJson.Encode(board)), "Undo failed.");
    board = history.Redo(board); Check(edited.SequenceEqual(BoardJson.Encode(board)), "Redo failed.");
});
Test("Editing after undo clears the redo branch", () =>
{
    var board = Example(); var history = new BoardHistory(); history.Push(board); board.Name = "B";
    board = history.Undo(board); history.Push(board); board.Name = "C";
    Check(!history.CanRedo && history.CanUndo, "History still exposes an abandoned redo branch.");
});
Test("Undo snapshots are isolated and history count is bounded", () =>
{
    var board = Example(); var history = new BoardHistory();
    for (var i = 0; i < 100; i++) { history.Push(board); board.Name = i.ToString(); }
    var count = 0; while (history.CanUndo) { board = history.Undo(board); count++; }
    Check(count == 80, "Undo count is not bounded at 80.");
    Check(board.Name == "19", "Snapshot content changed with the live board.");
});
Test("Future versions, missing pages and invalid dimensions are rejected", () =>
{
    var board = Example(); board.Version = 999; Reject(() => BoardJson.Decode(BoardJson.Encode(board)));
    board = Example(); board.Pages = []; Reject(() => BoardJson.Decode(BoardJson.Encode(board)));
    board = Example(); board.Pages[0].Width = -1; Reject(() => BoardJson.Decode(BoardJson.Encode(board)));
});
Test("Corrupt image and pressure data are rejected", () =>
{
    var board = Example(); board.Pages[0].Items[4].ImageData = "not base64!"; Reject(() => BoardJson.Decode(BoardJson.Encode(board)));
    board = Example(); board.Pages[0].Items[0].Points[0] = new(0, 0, 2); Reject(() => BoardJson.Decode(BoardJson.Encode(board)));
});
Test("Malformed archives fail without changing any source file", () =>
{
    var path = Path.Combine(output, "Not-a-board.slate"); File.WriteAllText(path, "Not a ZIP archive");
    Reject(() => BoardStore.Load(path)); Check(File.ReadAllText(path) == "Not a ZIP archive", "Invalid file was mutated.");
    using (var file = File.Create(path)) using (var zip = new ZipArchive(file, ZipArchiveMode.Create)) zip.CreateEntry("elsewhere.json");
    Reject(() => BoardStore.Load(path));
});
Test("PDF export writes portrait and landscape pages and replaces existing files", () =>
{
    var rgb = new byte[4 * 3 * 3];
    for (var i = 0; i < rgb.Length; i += 3) { rgb[i] = 30; rgb[i + 1] = 140; rgb[i + 2] = 100; }
    var path = Path.Combine(output, "Export.pdf"); File.WriteAllText(path, "Old file");
    PdfExporter.Save(path, [new(841.89, 595.28, 4, 3, rgb), new(595.28, 841.89, 4, 3, rgb)]);
    Check(File.ReadAllText(path).StartsWith("%PDF-1.4"), "PDF header missing.");
});
Test("Failed PDF export keeps the existing output intact", () =>
{
    var path = Path.Combine(output, "Keep.pdf"); File.WriteAllText(path, "Keep this file");
    Reject(() => PdfExporter.Save(path, []));
    Check(File.ReadAllText(path) == "Keep this file", "Failed export overwrote the old file.");
    Reject(() => PdfExporter.Save(path, [new(20, 20, 2, 2, [0])]));
});

Test("Ink and shapes far in every direction survive autosave with the saved camera", () =>
{
    var board = BoardDocument.Create();
    board.Pages[0].View = new CanvasView { CenterX = -1_000_000_000, CenterY = 2_000_000_000, Zoom = .125, IsSet = true };
    foreach (var (x, y) in new[] { (-1e9, -1e9), (1e9, -1e9), (-1e9, 1e9), (1e9, 1e9) })
    {
        board.Pages[0].Items.Add(new() { Kind = ItemKind.Rectangle, X = x, Y = y, Width = 120, Height = 80 });
        board.Pages[0].Items.Add(new() { Kind = ItemKind.Ink, Points = [new(x, y, .2f), new(x + 60, y + 100, .8f)] });
    }
    var path = Path.Combine(output, "Infinite.slate"); BoardStore.Save(path, board);
    var reopened = BoardStore.Load(path);
    Check(BoardJson.Encode(board).SequenceEqual(BoardJson.Encode(reopened)), "Far-away content or camera was changed.");
});
Test("Canvas panning has no page boundary and zoom keeps the cursor anchored", () =>
{
    var camera = new CanvasView { Zoom = .5 };
    camera.Pan(100000, -200000);
    Check(camera.CenterX == -200000 && camera.CenterY == 400000, "Camera stopped at a page edge.");
    var anchor = camera.ToWorld(173, 221, 1000, 700);
    camera.ZoomAt(2.5, 173, 221, 1000, 700);
    var after = camera.ToWorld(173, 221, 1000, 700);
    Check(Math.Abs(anchor.X - after.X) < 1e-7 && Math.Abs(anchor.Y - after.Y) < 1e-7, "Cursor anchor moved while zooming.");
    var screen = camera.ToScreen(after.X, after.Y, 1000, 700);
    Check(Math.Abs(screen.X - 173) < 1e-7 && Math.Abs(screen.Y - 221) < 1e-7, "Screen/world conversion is inconsistent.");
});
Test("Fit whole drawing frames content beyond all four former page edges", () =>
{
    var board = Example(); var page = board.Pages[0];
    page.Items.Add(new() { Kind = ItemKind.Arrow, X = -200000, Y = -350000, Width = -60000, Height = 120000 });
    page.Items.Add(new() { Kind = ItemKind.Ellipse, X = 500000, Y = 700000, Width = 40000, Height = 30000 });
    var bounds = CanvasGeometry.ContentBounds(page); var camera = new CanvasView(); camera.Fit(bounds, 1000, 700);
    Check(camera.VisibleBounds(1000, 700).Contains(bounds), "Fit drawing cropped distant content.");
    Check(camera.Zoom < .01, "Fit still uses the old 10% zoom floor.");
});
Test("All content fits A4 and Letter exports in portrait and landscape", () =>
{
    var page = Example().Pages[0];
    page.Items.Add(new() { Kind = ItemKind.Arrow, X = -300000, Y = 150000, Width = -60000, Height = -120000, Thickness = 20 });
    page.Items.Add(new() { Kind = ItemKind.Ink, Points = [new(900000, -400000), new(901000, -401000)] });
    foreach (var (w, h) in new[] { (1122.52, 793.70), (793.70, 1122.52), (1056d, 816d), (816d, 1056d) })
    {
        page.Width = w; page.Height = h; var layout = CanvasGeometry.FitForExport(page);
        Check(double.IsFinite(layout.Scale) && layout.Scale > 0, "Invalid export scale.");
        foreach (var item in page.Items)
        {
            var r = CanvasGeometry.ItemBounds(item); var top = layout.Map(r.X, r.Y); var bottom = layout.Map(r.Right, r.Bottom);
            Check(top.X >= 24 - 1e-6 && top.Y >= 24 - 1e-6 && bottom.X <= w - 24 + 1e-6 && bottom.Y <= h - 24 + 1e-6, "An object is cropped by the export sheet.");
            Check(Math.Abs((bottom.X - top.X) / r.Width - layout.Scale) < 1e-6, "Export distorted the horizontal scale.");
            Check(Math.Abs((bottom.Y - top.Y) / r.Height - layout.Scale) < 1e-6, "Export distorted the vertical scale.");
        }
    }
});
Test("Export paper changes never resize the actual board objects or move the camera", () =>
{
    var board = Example(); var page = board.Pages[0]; var before = BoardJson.Encode(board);
    var originalWidth = page.Width; var originalHeight = page.Height;
    page.Width = 816; page.Height = 1056;
    _ = CanvasGeometry.FitForExport(page);
    page.Width = originalWidth; page.Height = originalHeight;
    Check(before.SequenceEqual(BoardJson.Encode(board)), "Export changed the editable board.");
});
Test("Very wide and tall canvases export to a bounded sheet without huge image dimensions", () =>
{
    foreach (var vertical in new[] { false, true })
    {
        var page = new BoardPage { Items = [new() { Kind = ItemKind.Rectangle, X = -1e10, Y = -1e10, Width = vertical ? 100 : 2e10, Height = vertical ? 2e10 : 100 }] };
        var layout = CanvasGeometry.FitForExport(page);
        Check(layout.Scale is > 0 and < .0001 && layout.PageWidth < 1200 && layout.PageHeight < 1200, "Export image grew with canvas extent.");
        var bounds = CanvasGeometry.ContentBounds(page); var a = layout.Map(bounds.X, bounds.Y); var b = layout.Map(bounds.Right, bounds.Bottom);
        Check(a.X >= 23.99 && a.Y >= 23.99 && b.X <= page.Width - 23.99 && b.Y <= page.Height - 23.99, "Extreme aspect ratio was cropped.");
    }
});
Test("Version 1 boards migrate without moving content and retain byte-identical backups", () =>
{
    var legacy = Example(); legacy.Version = 1;
    var node = System.Text.Json.Nodes.JsonNode.Parse(BoardJson.Encode(legacy))!;
    foreach (var page in node["Pages"]!.AsArray()) page!.AsObject().Remove("View");
    var path = Path.Combine(output, "Legacy.slate");
    using (var file = File.Create(path))
    using (var zip = new ZipArchive(file, ZipArchiveMode.Create))
    using (var entry = zip.CreateEntry("board.json").Open()) entry.Write(Encoding.UTF8.GetBytes(node.ToJsonString()));
    var original = File.ReadAllBytes(path); var upgraded = BoardStore.Load(path);
    Check(upgraded.Version == 3 && upgraded.SourceVersion == 1, "Version 1 was not recognized and upgraded.");
    Check(upgraded.Pages[0].Items[0].Points.SequenceEqual(legacy.Pages[0].Items[0].Points), "Migration moved ink.");
    Check(upgraded.Pages[0].Items[4].ImageData == legacy.Pages[0].Items[4].ImageData, "Migration lost an embedded image.");
    var backup = BoardStore.BackupLegacyFile(path); BoardStore.Save(path, upgraded);
    Check(original.SequenceEqual(File.ReadAllBytes(backup)), "The original-format backup changed.");
    Check(BoardStore.Load(path).SourceVersion == 3, "The new version did not persist.");
});
Test("Empty infinite canvases have valid export layouts and invalid views are rejected", () =>
{
    var page = new BoardPage(); var layout = CanvasGeometry.FitForExport(page);
    Check(layout.Scale > 0 && double.IsFinite(layout.Scale), "Empty canvas layout is invalid.");
    var board = BoardDocument.Create(); board.Pages[0].View.Zoom = 0;
    Reject(() => BoardJson.Decode(BoardJson.Encode(board)));
});

Test("Independent fill colours and 0–100% opacity survive save, reopen and copy", () =>
{
    var board = BoardDocument.Create();
    foreach (var opacity in new[] { 0d, .35, 1d })
        board.Pages[0].Items.Add(new() { Kind = ItemKind.Rectangle, X = 10, Y = 20, Width = 100, Height = 80, Filled = true, Color = "#3276CC", FillColor = "#DE5F64", FillOpacity = opacity });
    var path = Path.Combine(output, "Fill-colours.slate"); BoardStore.Save(path, board);
    var reopened = BoardStore.Load(path);
    Check(BoardJson.Encode(board).SequenceEqual(BoardJson.Encode(reopened)), "Fill settings did not survive reopening.");
    var copy = reopened.Pages[0].Items[1].Copy();
    Check(copy.FillColor == "#DE5F64" && copy.FillOpacity == .35 && copy.Color == "#3276CC", "Fill colour was coupled to the outline or lost when copied.");
});
Test("Fill-only changes undo and redo without changing geometry or outline", () =>
{
    var board = BoardDocument.Create(); var item = new BoardItem { Kind = ItemKind.Ellipse, X = -50000, Y = 80000, Width = 100, Height = 150, Color = "#3276CC", FillColor = "#DE5F64", Filled = true, FillOpacity = 1 };
    board.Pages[0].Items.Add(item); var history = new BoardHistory(); history.Push(board);
    item.FillColor = "#386F64"; item.FillOpacity = .3;
    board = history.Undo(board); var undone = board.Pages[0].Items[0];
    Check(undone.FillColor == "#DE5F64" && undone.FillOpacity == 1 && undone.Color == "#3276CC" && undone.X == -50000, "Undo changed the wrong properties.");
    board = history.Redo(board); var redone = board.Pages[0].Items[0];
    Check(redone.FillColor == "#386F64" && redone.FillOpacity == .3 && redone.Color == "#3276CC" && redone.Height == 150, "Redo lost the edited fill or changed geometry.");
});
Test("Invalid fill colours and opacity are rejected before replacing a saved board", () =>
{
    var board = Example(); var path = Path.Combine(output, "Valid-fills.slate"); BoardStore.Save(path, board); var bytes = File.ReadAllBytes(path);
    board.Pages[0].Items[2].FillOpacity = 1.1; Reject(() => BoardStore.Save(path, board));
    board.Pages[0].Items[2].FillOpacity = -.1; Reject(() => BoardStore.Save(path, board));
    board.Pages[0].Items[2].FillOpacity = 1; board.Pages[0].Items[2].FillColor = "#GG0000"; Reject(() => BoardStore.Save(path, board));
    Check(bytes.SequenceEqual(File.ReadAllBytes(path)), "An invalid fill replaced the saved board.");
});
Test("Version 2 shaded shapes retain their old appearance and an original-format backup", () =>
{
    var legacy = Example(); legacy.Version = 2;
    var node = System.Text.Json.Nodes.JsonNode.Parse(BoardJson.Encode(legacy))!;
    foreach (var page in node["Pages"]!.AsArray())
        foreach (var item in page!["Items"]!.AsArray()) { item!.AsObject().Remove("FillColor"); item.AsObject().Remove("FillOpacity"); }
    var path = Path.Combine(output, "Legacy-v2.slate");
    using (var file = File.Create(path))
    using (var zip = new ZipArchive(file, ZipArchiveMode.Create))
    using (var entry = zip.CreateEntry("board.json").Open()) entry.Write(Encoding.UTF8.GetBytes(node.ToJsonString()));
    var bytes = File.ReadAllBytes(path); var opened = BoardStore.Load(path); var shape = opened.Pages[0].Items[2];
    Check(opened.Version == 3 && opened.SourceVersion == 2 && shape.FillColor is null && shape.FillOpacity == .16 && shape.Filled, "Migration changed the appearance of an existing shaded shape.");
    var backup = BoardStore.BackupLegacyFile(path, opened.SourceVersion); BoardStore.Save(path, opened);
    Check(backup.EndsWith(".v2-backup.slate") && bytes.SequenceEqual(File.ReadAllBytes(backup)), "Version 2 backup is missing or changed.");
});
Test("Scrollbar arrows can keep navigating past the original range in every direction", () =>
{
    foreach (var direction in new[] { -1, 1 })
    {
        var center = 0d; var first = CanvasScrollRange.Create(-320, 320, center, 800, 1);
        for (var step = 0; step < 1000; step++)
        {
            var range = CanvasScrollRange.Create(-320, 320, center, 800, 1);
            var next = center + direction * range.SmallChange;
            Check(next > range.Minimum && next < range.Maximum, "An arrow reached a fixed canvas edge.");
            center = next;
        }
        Check(direction < 0 ? center < first.Minimum : center > first.Maximum, "The scrollbar did not expand past its original extent.");
    }
});
Test("Scrollbar step sizes stay consistent on screen across zoom and distant coordinates", () =>
{
    foreach (var zoom in new[] { 1e-6, .25, 1, 8 })
    {
        var camera = new CanvasView { CenterX = -1e10, CenterY = 1e10, Zoom = zoom };
        var range = CanvasScrollRange.Create(-1e10 - 1000, 1e10, camera.CenterX, 1000 / zoom, zoom);
        Check(range.Minimum < camera.CenterX && range.Maximum > camera.CenterX && range.ViewportSize > 0, "The current camera is outside the navigation range.");
        Check(Math.Abs(range.SmallChange * zoom - 40) < 1e-8, "Arrow speed changes with zoom.");
        Check(Math.Abs(range.LargeChange * zoom - 900) < 1e-8, "Track click distance changes with zoom.");
    }
});

Console.WriteLine($"\n{passed} passed; {failed} failed. Artifacts: {output}");
return failed == 0 ? 0 : 1;

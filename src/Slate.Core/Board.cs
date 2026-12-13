using System.Text.Json;
using System.Text.Json.Serialization;

namespace Slate.Core;

public enum ItemKind { Ink, Line, Arrow, Rectangle, Ellipse, Image, Text }
public enum PagePattern { Plain, Dots, Grid, Ruled }
public sealed record InkPoint(double X, double Y, float Pressure = .5f);

public sealed class BoardItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public long CreatedOrder { get; set; } = DateTime.UtcNow.Ticks;
    public ItemKind Kind { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public string Color { get; set; } = "#243247";
    public double Thickness { get; set; } = 3;
    public bool Highlighter { get; set; }
    public bool Filled { get; set; }
    // Missing properties retain the appearance of boards written by Slate 1.0/1.1.
    public string? FillColor { get; set; }
    public double FillOpacity { get; set; } = .16;
    public List<InkPoint> Points { get; set; } = [];
    public string? ImageData { get; set; }
    public string Text { get; set; } = "";
    public double FontSize { get; set; } = 24;

    public BoardItem Copy() => JsonSerializer.Deserialize<BoardItem>(JsonSerializer.SerializeToUtf8Bytes(this, BoardJson.Options), BoardJson.Options)!;
}

public sealed class BoardPage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "Canvas 1";
    public double Width { get; set; } = 1122.52;
    public double Height { get; set; } = 793.70;
    public string Background { get; set; } = "#FFFFFF";
    public PagePattern Pattern { get; set; }
    public CanvasView View { get; set; } = new();
    public List<BoardItem> Items { get; set; } = [];
}

public sealed class BoardDocument
{
    public int Version { get; set; } = 3;
    [JsonIgnore] public int SourceVersion { get; internal set; } = 3;
    public string Name { get; set; } = "Untitled board";
    public List<BoardPage> Pages { get; set; } = [new()];
    public static BoardDocument Create() => new();
}

public static class BoardJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        Converters = { new JsonStringEnumConverter() },
        MaxDepth = 32,
        PropertyNameCaseInsensitive = false
    };

    public static byte[] Encode(BoardDocument board) => JsonSerializer.SerializeToUtf8Bytes(board, Options);
    public static BoardDocument Decode(byte[] bytes)
    {
        var board = JsonSerializer.Deserialize<BoardDocument>(bytes, Options) ?? throw new InvalidDataException("This board is empty.");
        Validate(board);
        board.SourceVersion = board.Version;
        board.Version = 3;
        return board;
    }

    public static void Validate(BoardDocument board)
    {
        if (board.Version is not (1 or 2 or 3)) throw new InvalidDataException("This file was created with a different Slate format. Please update Slate.");
        if (board.Name is null || board.Name.Length > 1000 || board.Pages is null || board.Pages.Count is < 1 or > 500)
            throw new InvalidDataException("The board has an invalid name or page count.");
        long points = 0, imageBytes = 0;
        foreach (var page in board.Pages)
        {
            if (page is null || !Finite(page.Width, 100, 5000) || !Finite(page.Height, 100, 5000) || !ColorValid(page.Background) || !Enum.IsDefined(page.Pattern) || page.Items is null || page.Items.Count > 50000 || page.Name is null || page.Name.Length > 1000)
                throw new InvalidDataException("The board contains an invalid page.");
            if (page.View is null || !double.IsFinite(page.View.CenterX) || !double.IsFinite(page.View.CenterY) || !Finite(page.View.Zoom, CanvasView.MinZoom, CanvasView.MaxZoom))
                throw new InvalidDataException("The board contains an invalid canvas view.");
            foreach (var item in page.Items)
            {
                if (item is null || !Enum.IsDefined(item.Kind) || !double.IsFinite(item.X) || !double.IsFinite(item.Y) || !double.IsFinite(item.Width) || !double.IsFinite(item.Height) || !double.IsFinite(item.X + item.Width) || !double.IsFinite(item.Y + item.Height) || !Finite(item.Thickness, .1, 200) || !Finite(item.FontSize, 6, 500) || !ColorValid(item.Color) || item.Points is null || item.Text is null || item.Text.Length > 100000)
                    throw new InvalidDataException("The board contains an invalid object.");
                if (item.FillColor is not null && !ColorValid(item.FillColor) || !Finite(item.FillOpacity, 0, 1))
                    throw new InvalidDataException("The board contains an invalid shape fill.");
                points += item.Points.Count;
                if (points > 3000000 || item.Points.Any(p => p is null || !double.IsFinite(p.X) || !double.IsFinite(p.Y) || !float.IsFinite(p.Pressure) || p.Pressure is < 0 or > 1))
                    throw new InvalidDataException("The board contains invalid or excessive ink data.");
                if (item.Kind == ItemKind.Ink && item.Points.Count == 0) throw new InvalidDataException("An ink stroke is empty.");
                if (item.Kind == ItemKind.Image)
                {
                    if (string.IsNullOrEmpty(item.ImageData) || item.Width <= 0 || item.Height <= 0) throw new InvalidDataException("An image is missing.");
                    imageBytes += item.ImageData.Length;
                    if (imageBytes > 180_000_000) throw new InvalidDataException("This board contains too much image data.");
                    try { _ = Convert.FromBase64String(item.ImageData); }
                    catch (FormatException e) { throw new InvalidDataException("An image is damaged.", e); }
                }
            }
            var bounds = CanvasGeometry.ContentBounds(page);
            if (!double.IsFinite(bounds.Width) || !double.IsFinite(bounds.Height) || !double.IsFinite(bounds.X) || !double.IsFinite(bounds.Y) || !double.IsFinite(bounds.Right) || !double.IsFinite(bounds.Bottom))
                throw new InvalidDataException("The canvas coordinates are outside the supported numeric range.");
        }
    }

    private static bool Finite(double v, double min, double max) => double.IsFinite(v) && v >= min && v <= max;
    private static bool ColorValid(string? c) => c is { Length: 7 } && c[0] == '#' && c.Skip(1).All(Uri.IsHexDigit);
}

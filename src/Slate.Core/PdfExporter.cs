using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Slate.Core;

public sealed record RasterPage(double WidthPoints, double HeightPoints, int PixelWidth, int PixelHeight, byte[] Rgb);

// PDF 1.4 with lossless, compressed RGB pages. No printer or PDF software required.
public static class PdfExporter
{
    public static void Save(string path, IEnumerable<RasterPage> pages)
    {
        AtomicFile.Write(path, stream => Write(stream, pages));
    }

    public static void Write(Stream stream, IEnumerable<RasterPage> pages)
    {
        var offsets = new SortedDictionary<int, long>();
        var pageIds = new List<int>();
        void Text(string value) => stream.Write(Encoding.ASCII.GetBytes(value));
        string Num(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        void Start(int id) { offsets[id] = stream.Position; Text($"{id} 0 obj\n"); }
        Text("%PDF-1.4\n%Slate\n");
        Start(1); Text("<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
        foreach (var page in pages)
        {
            if (page.PixelWidth <= 0 || page.PixelHeight <= 0 || !double.IsFinite(page.WidthPoints) || page.WidthPoints <= 0 || !double.IsFinite(page.HeightPoints) || page.HeightPoints <= 0 || page.Rgb.LongLength != (long)page.PixelWidth * page.PixelHeight * 3)
                throw new ArgumentException("Invalid PDF page dimensions or pixels.");
            var id = 3 + pageIds.Count * 3;
            pageIds.Add(id);
            Start(id);
            Text($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {Num(page.WidthPoints)} {Num(page.HeightPoints)}] /Resources << /XObject << /Im0 {id + 1} 0 R >> >> /Contents {id + 2} 0 R >>\nendobj\n");
            using var compressed = new MemoryStream();
            using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, true)) zlib.Write(page.Rgb);
            Start(id + 1);
            Text($"<< /Type /XObject /Subtype /Image /Width {page.PixelWidth} /Height {page.PixelHeight} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode /Length {compressed.Length} >>\nstream\n");
            compressed.Position = 0; compressed.CopyTo(stream);
            Text("\nendstream\nendobj\n");
            var commands = $"q\n{Num(page.WidthPoints)} 0 0 {Num(page.HeightPoints)} 0 0 cm\n/Im0 Do\nQ\n";
            Start(id + 2); Text($"<< /Length {Encoding.ASCII.GetByteCount(commands)} >>\nstream\n{commands}endstream\nendobj\n");
        }
        if (pageIds.Count == 0) throw new ArgumentException("A PDF needs at least one page.");
        Start(2); Text($"<< /Type /Pages /Count {pageIds.Count} /Kids [{string.Join(' ', pageIds.Select(p => $"{p} 0 R"))}] >>\nendobj\n");
        var xref = stream.Position;
        Text($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets.Values) Text(offset.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
        Text($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
    }
}

using System.IO.Compression;

namespace Slate.Core;

public static class BoardStore
{
    public static string BackupLegacyFile(string path, int version = 1)
    {
        var backup = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, Path.GetFileNameWithoutExtension(path) + $".v{version}-backup.slate");
        var candidate = backup;
        for (var i = 2; File.Exists(candidate); i++) candidate = Path.Combine(Path.GetDirectoryName(backup)!, Path.GetFileNameWithoutExtension(backup) + $" ({i}).slate");
        AtomicFile.Write(candidate, output => { using var input = File.OpenRead(path); input.CopyTo(output); });
        return candidate;
    }
    public const long MaxFileBytes = 220_000_000;
    public static void Save(string path, BoardDocument board)
    {
        BoardJson.Validate(board);
        var bytes = BoardJson.Encode(board);
        if (bytes.Length > MaxFileBytes) throw new InvalidDataException("This board is too large to save. Please split it into smaller boards.");
        AtomicFile.Write(path, output =>
        {
            using var zip = new ZipArchive(output, ZipArchiveMode.Create, true);
            using var entry = zip.CreateEntry("board.json", CompressionLevel.Optimal).Open();
            entry.Write(bytes);
        });
    }

    public static BoardDocument Load(string path)
    {
        using var input = File.OpenRead(path);
        if (input.Length > MaxFileBytes) throw new InvalidDataException("This file is too large to open.");
        using var zip = new ZipArchive(input, ZipArchiveMode.Read);
        var entry = zip.GetEntry("board.json") ?? throw new InvalidDataException("This is not a Slate board.");
        if (entry.Length > MaxFileBytes) throw new InvalidDataException("This board expands beyond the supported size.");
        using var stream = entry.Open();
        using var output = new MemoryStream();
        var buffer = new byte[65536];
        int count;
        while ((count = stream.Read(buffer)) > 0)
        {
            if (output.Length + count > MaxFileBytes) throw new InvalidDataException("This board expands beyond the supported size.");
            output.Write(buffer, 0, count);
        }
        return BoardJson.Decode(output.ToArray());
    }
}

public static class AtomicFile
{
    public static void Write(string path, Action<Stream> write)
    {
        path = Path.GetFullPath(path);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                write(stream);
                stream.Flush(true);
            }
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}

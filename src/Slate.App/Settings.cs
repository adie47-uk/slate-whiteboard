using System.IO;
using System.Text.Json;

namespace Slate.App;

public sealed class Settings
{
    public bool Dark { get; set; }
    public string BoardDirectory { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Slate Boards");
    public string? LastFile { get; set; }
    public List<string> RecentFiles { get; set; } = [];
    public static string DataDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Slate");
    public static Settings Load()
    {
        try
        {
            var settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(Path.Combine(DataDirectory, "settings.json"))) ?? new();
            settings.RecentFiles ??= [];
            if (string.IsNullOrWhiteSpace(settings.BoardDirectory)) settings.BoardDirectory = new Settings().BoardDirectory;
            return settings;
        }
        catch { return new(); }
    }
    public void Save()
    {
        try { Directory.CreateDirectory(DataDirectory); File.WriteAllText(Path.Combine(DataDirectory, "settings.json"), JsonSerializer.Serialize(this)); }
        catch { /* A read-only settings folder must never prevent board saving. */ }
    }
    public void Remember(string path)
    {
        LastFile = path;
        RecentFiles.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        RecentFiles.Insert(0, path);
        RecentFiles = RecentFiles.Take(12).ToList();
        Save();
    }
}

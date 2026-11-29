using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Jardines.Models;

namespace Jardines.Services;

public sealed class ConfigStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string Folder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Jardines");

    public string ConfigPath => Path.Combine(Folder, "config.json");
    public string SnapshotFolder => Path.Combine(Folder, "snapshots");

    public AppConfig Load() => LoadFrom(ConfigPath) ?? LoadLegacy() ?? new AppConfig();

    /// <summary>The project was first called Paddock; pick up a config saved under that name (read-only).</summary>
    private AppConfig? LoadLegacy()
    {
        var legacy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Paddock", "config.json");
        try
        {
            if (!File.Exists(legacy)) return null;
            var json = File.ReadAllText(legacy).Replace("\"HiddenByPaddock\"", "\"HiddenByJardines\"");
            return JsonSerializer.Deserialize<AppConfig>(json, Json);
        }
        catch (Exception ex)
        {
            Log.Error("Could not import the old Paddock config", ex);
            return null;
        }
    }

    public AppConfig? LoadFrom(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            return JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(path), Json);
        }
        catch (Exception ex)
        {
            Log.Error($"Could not read {path}", ex);
            return null;
        }
    }

    public void Save(AppConfig config) => SaveTo(ConfigPath, config);

    public void SaveTo(string path, AppConfig config)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(config, Json));
        File.Move(tmp, path, overwrite: true);
    }

    public string SaveSnapshot(AppConfig config)
    {
        var path = Path.Combine(SnapshotFolder, DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss") + ".json");
        SaveTo(path, config);
        return path;
    }

    public IEnumerable<string> ListSnapshots() =>
        Directory.Exists(SnapshotFolder)
            ? Directory.GetFiles(SnapshotFolder, "*.json").OrderByDescending(f => f)
            : Enumerable.Empty<string>();
}

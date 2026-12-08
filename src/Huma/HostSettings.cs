using System.IO;
using System.Text.Json;

namespace Huma;

/// <summary>
/// HUMA's own settings (huma.json, next to the modules' settings): which modules are on. Each module
/// keeps its own settings file.
/// </summary>
internal sealed class HostSettings
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Module id → on. A module missing here is on (new modules start on).</summary>
    public Dictionary<string, bool> Modules { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public static string FilePath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Jardines", "huma.json");

    public bool IsOn(string id) => !Modules.TryGetValue(id, out var on) || on;

    public static HostSettings Load()
    {
        try
        {
            if (File.Exists(FilePath) && JsonSerializer.Deserialize<HostSettings>(File.ReadAllText(FilePath), Json) is { } loaded)
            {
                loaded.Modules = new Dictionary<string, bool>(loaded.Modules ?? new(), StringComparer.OrdinalIgnoreCase);
                return loaded;
            }
        }
        catch (Exception ex)
        {
            Log.Error($"Could not read {FilePath}; all modules are on", ex);
        }
        return new HostSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath + ".tmp", JsonSerializer.Serialize(this, Json));
            File.Move(FilePath + ".tmp", FilePath, overwrite: true);
        }
        catch (Exception ex)
        {
            Log.Error($"Could not save {FilePath}", ex);
        }
    }
}

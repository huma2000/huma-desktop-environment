using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using MagicStart.Models;

namespace MagicStart.Services;

/// <summary>Reads and writes start.json. A damaged file is kept aside and the defaults are used.</summary>
public sealed class StartStore : SettingsStore<StartSettings>
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public StartStore() : this(HumaPaths.ModuleFolder("MagicStart")) { }

    /// <summary>A store in another folder (for tests).</summary>
    internal StartStore(string folder) => Folder = folder;

    public string Folder { get; }
    public string FilePath => Path.Combine(Folder, "start.json");

    protected override StartSettings Read()
    {
        if (!File.Exists(FilePath)) return new StartSettings();
        try
        {
            return JsonSerializer.Deserialize<StartSettings>(File.ReadAllText(FilePath), Json) ?? new StartSettings();
        }
        catch (Exception ex)
        {
            var broken = Path.Combine(Folder, $"start.broken {DateTime.Now:yyyy-MM-dd HH-mm-ss}.json");
            Log.Error($"The Start menu's settings could not be read; they were kept as {broken}", ex);
            try { File.Copy(FilePath, broken, overwrite: true); }
            catch (Exception copy) { Log.Error("Could not keep the unreadable Start menu settings", copy); }
            return new StartSettings();
        }
    }

    public void Save(StartSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(settings, Json));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception ex)
        {
            Log.Error("Saving the Start menu's settings failed", ex);
        }
    }
}

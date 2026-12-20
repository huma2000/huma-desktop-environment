using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Spells.Models;

namespace Spells.Services;

/// <summary>Reads and writes gestures.json. A damaged file is kept aside and the usual gestures are used.</summary>
internal sealed class SpellStore : SettingsStore<SpellSettings>
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public SpellStore() : this(HumaPaths.ModuleFolder("Spells")) { }

    /// <summary>A store in another folder (for tests).</summary>
    internal SpellStore(string folder) => Folder = folder;

    public string Folder { get; }
    public string FilePath => Path.Combine(Folder, "spells.json");

    protected override SpellSettings Read()
    {
        if (!File.Exists(FilePath)) return new SpellSettings().Normalize();
        try
        {
            return (JsonSerializer.Deserialize<SpellSettings>(File.ReadAllText(FilePath), Json) ?? new SpellSettings()).Normalize();
        }
        catch (Exception ex)
        {
            var broken = Path.Combine(Folder, $"spells.broken {DateTime.Now:yyyy-MM-dd HH-mm-ss}.json");
            Log.Error($"The gestures' settings could not be read; they were kept as {broken}", ex);
            try { File.Copy(FilePath, broken, overwrite: true); }
            catch (Exception copy) { Log.Error("Could not keep the unreadable gestures' settings", copy); }
            return new SpellSettings().Normalize();
        }
    }

    public void Save(SpellSettings settings)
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
            Log.Error("Saving the gestures' settings failed", ex);
        }
    }
}

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Gestures.Models;

namespace Gestures.Services;

/// <summary>Reads and writes gestures.json. A damaged file is kept aside and the usual gestures are used.</summary>
internal sealed class GestureStore
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public GestureStore() : this(HumaPaths.ModuleFolder("Gestures")) { }

    /// <summary>A store in another folder (for tests).</summary>
    internal GestureStore(string folder) => Folder = folder;

    public string Folder { get; }
    public string FilePath => Path.Combine(Folder, "gestures.json");

    public GestureSettings Load()
    {
        if (!File.Exists(FilePath)) return new GestureSettings().Normalize();
        try
        {
            return (JsonSerializer.Deserialize<GestureSettings>(File.ReadAllText(FilePath), Json) ?? new GestureSettings()).Normalize();
        }
        catch (Exception ex)
        {
            var broken = Path.Combine(Folder, $"gestures.broken {DateTime.Now:yyyy-MM-dd HH-mm-ss}.json");
            Log.Error($"The gestures' settings could not be read; they were kept as {broken}", ex);
            try { File.Copy(FilePath, broken, overwrite: true); }
            catch (Exception copy) { Log.Error("Could not keep the unreadable gestures' settings", copy); }
            return new GestureSettings().Normalize();
        }
    }

    public void Save(GestureSettings settings)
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

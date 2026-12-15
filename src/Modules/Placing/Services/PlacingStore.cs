using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Placing.Models;

namespace Placing.Services;

/// <summary>Reads and writes placing.json. A damaged file is kept aside and the first settings used.</summary>
internal sealed class PlacingStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public PlacingStore() : this(HumaPaths.ModuleFolder("Placing")) { }

    internal PlacingStore(string folder) => Folder = folder;

    public string Folder { get; }
    public string FilePath => Path.Combine(Folder, "placing.json");

    public PlacingSettings Load()
    {
        if (!File.Exists(FilePath)) return new PlacingSettings().Normalize();
        try
        {
            return (JsonSerializer.Deserialize<PlacingSettings>(File.ReadAllText(FilePath), Json) ?? new PlacingSettings()).Normalize();
        }
        catch (Exception ex)
        {
            var broken = Path.Combine(Folder, $"placing.broken {DateTime.Now:yyyy-MM-dd HH-mm-ss}.json");
            Log.Error($"The window placing settings could not be read; they were kept as {broken}", ex);
            try { File.Copy(FilePath, broken, overwrite: true); }
            catch (Exception copy) { Log.Error("Could not keep the unreadable window placing settings", copy); }
            return new PlacingSettings().Normalize();
        }
    }

    public void Save(PlacingSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(FilePath + ".tmp", JsonSerializer.Serialize(settings, Json));
            File.Move(FilePath + ".tmp", FilePath, overwrite: true);
        }
        catch (Exception ex)
        {
            Log.Error("Saving the window placing settings failed", ex);
        }
    }
}

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using MagicSnap.Models;

namespace MagicSnap.Services;

/// <summary>Reads and writes placing.json. A damaged file is kept aside and the first settings used.</summary>
internal sealed class SnapStore : SettingsStore<SnapSettings>
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public SnapStore() : this(HumaPaths.ModuleFolder("MagicSnap")) { }

    internal SnapStore(string folder) => Folder = folder;

    public string Folder { get; }
    public string FilePath => Path.Combine(Folder, "magicsnap.json");

    protected override SnapSettings Read()
    {
        if (!File.Exists(FilePath)) return new SnapSettings().Normalize();
        try
        {
            return (JsonSerializer.Deserialize<SnapSettings>(File.ReadAllText(FilePath), Json) ?? new SnapSettings()).Normalize();
        }
        catch (Exception ex)
        {
            var broken = Path.Combine(Folder, $"magicsnap.broken {DateTime.Now:yyyy-MM-dd HH-mm-ss}.json");
            Log.Error($"The window placing settings could not be read; they were kept as {broken}", ex);
            try { File.Copy(FilePath, broken, overwrite: true); }
            catch (Exception copy) { Log.Error("Could not keep the unreadable window placing settings", copy); }
            return new SnapSettings().Normalize();
        }
    }

    public void Save(SnapSettings settings)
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

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Docks.Models;

namespace Docks.Services;

/// <summary>Reads and writes docks.json. A damaged file is kept aside and the docks start empty.</summary>
public sealed class DocksStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public DocksStore() : this(HumaPaths.ModuleFolder("Docks")) { }

    /// <summary>A store in another folder (for tests).</summary>
    internal DocksStore(string folder) => Folder = folder;

    public string Folder { get; }
    public string FilePath => Path.Combine(Folder, "docks.json");

    public DocksConfig Load()
    {
        if (!File.Exists(FilePath)) return new DocksConfig();
        try
        {
            return JsonSerializer.Deserialize<DocksConfig>(File.ReadAllText(FilePath), Json) ?? new DocksConfig();
        }
        catch (Exception ex)
        {
            var broken = Path.Combine(Folder, $"docks.broken {DateTime.Now:yyyy-MM-dd HH-mm-ss}.json");
            Log.Error($"The docks file could not be read; it was kept as {broken}", ex);
            try { File.Copy(FilePath, broken, overwrite: true); }
            catch (Exception copy) { Log.Error("Could not keep the unreadable docks file", copy); }
            return new DocksConfig();
        }
    }

    public void Save(DocksConfig config)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(config, Json));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception ex)
        {
            Log.Error("Saving the docks failed", ex);
        }
    }
}

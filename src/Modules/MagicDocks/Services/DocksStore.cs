using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using MagicDocks.Models;

namespace MagicDocks.Services;

/// <summary>Reads and writes docks.json. A damaged file is kept aside and the docks start empty.</summary>
public sealed class DocksStore : SettingsStore<DocksConfig>
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public DocksStore() : this(HumaPaths.ModuleFolder("MagicDocks")) { }

    /// <summary>Desktop widgets as a snapshot keeps them (as docks.json has them).</summary>
    internal static System.Text.Json.Nodes.JsonNode? ToNode(List<DesktopWidget> widgets) => JsonSerializer.SerializeToNode(widgets, Json);

    /// <summary>Desktop widgets from a snapshot; null if it isn't a list of them.</summary>
    internal static List<DesktopWidget>? WidgetsFrom(System.Text.Json.Nodes.JsonNode node)
    {
        try
        {
            return node.Deserialize<List<DesktopWidget>>(Json);
        }
        catch (JsonException ex)
        {
            Log.Error("The snapshot's desktop widgets couldn't be read", ex);
            return null;
        }
    }

    /// <summary>A store in another folder (for tests).</summary>
    internal DocksStore(string folder) => Folder = folder;

    public string Folder { get; }
    public string FilePath => Path.Combine(Folder, "docks.json");

    protected override DocksConfig Read()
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

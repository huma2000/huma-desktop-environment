using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Groups.Models;

namespace Groups.Services;

/// <summary>Reads and writes groups.json. A damaged file is kept aside and the defaults are used.</summary>
public sealed class GroupsStore
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public GroupsStore() : this(HumaPaths.ModuleFolder("Groups")) { }

    /// <summary>A store in another folder (for tests).</summary>
    internal GroupsStore(string folder) => Folder = folder;

    public string Folder { get; }
    public string FilePath => Path.Combine(Folder, "groups.json");

    public GroupsSettings Load()
    {
        if (!File.Exists(FilePath)) return new GroupsSettings().Normalize();
        try
        {
            return (JsonSerializer.Deserialize<GroupsSettings>(File.ReadAllText(FilePath), Json) ?? new GroupsSettings()).Normalize();
        }
        catch (Exception ex)
        {
            var broken = Path.Combine(Folder, $"groups.broken {DateTime.Now:yyyy-MM-dd HH-mm-ss}.json");
            Log.Error($"The window groups' settings could not be read; they were kept as {broken}", ex);
            try { File.Copy(FilePath, broken, overwrite: true); }
            catch (Exception copy) { Log.Error("Could not keep the unreadable window groups settings", copy); }
            return new GroupsSettings().Normalize();
        }
    }

    public void Save(GroupsSettings settings)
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
            Log.Error("Saving the window groups' settings failed", ex);
        }
    }
}

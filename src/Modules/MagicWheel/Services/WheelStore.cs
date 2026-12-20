using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using MagicWheel.Models;

namespace MagicWheel.Services;

/// <summary>Reads and writes magicwheel.json, and menus exported to .humawheel files. A damaged file is kept aside and the defaults are used.</summary>
public sealed class WheelStore : SettingsStore<WheelSettings>
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public WheelStore() : this(HumaPaths.ModuleFolder("MagicWheel")) { }

    /// <summary>A store in another folder (for tests).</summary>
    internal WheelStore(string folder) => Folder = folder;

    public string Folder { get; }
    public string FilePath => Path.Combine(Folder, "magicwheel.json");

    protected override WheelSettings Read()
    {
        if (!File.Exists(FilePath)) return new WheelSettings().Normalize();
        try
        {
            return (JsonSerializer.Deserialize<WheelSettings>(File.ReadAllText(FilePath), Json) ?? new WheelSettings()).Normalize();
        }
        catch (Exception ex)
        {
            var broken = Path.Combine(Folder, $"magicwheel.broken {DateTime.Now:yyyy-MM-dd HH-mm-ss}.json");
            Log.Error($"The magic wheel's settings could not be read; they were kept as {broken}", ex);
            try { File.Copy(FilePath, broken, overwrite: true); }
            catch (Exception copy) { Log.Error("Could not keep the unreadable magic wheel settings", copy); }
            return new WheelSettings().Normalize();
        }
    }

    public void Save(WheelSettings settings)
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
            Log.Error("Saving the magic wheel's settings failed", ex);
        }
    }

    /// <summary>The menus as a file to share (no usage, no settings of this PC).</summary>
    public static string Export(IEnumerable<WheelMenu> menus) => JsonSerializer.Serialize(new MenuFile { Menus = menus.Select(m => m.Copy()).ToList() }, Json);

    /// <summary>Menus from a shared file; null if it isn't one.</summary>
    public static List<WheelMenu>? Import(string text)
    {
        try
        {
            var file = JsonSerializer.Deserialize<MenuFile>(text, Json);
            if (file?.Menus is not { Count: > 0 } menus || file.Format != MenuFile.Kind) return null;
            foreach (var menu in menus)
            {
                menu.Programs ??= new();
                menu.Items ??= new();
                menu.Name ??= "";
            }
            return menus;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed class MenuFile
    {
        public const string Kind = "HUMA magic wheels";
        public string Format { get; set; } = Kind;
        public List<WheelMenu> Menus { get; set; } = new();
    }
}

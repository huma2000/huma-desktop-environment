using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Radial.Models;

namespace Radial.Services;

/// <summary>Reads and writes radial.json, and menus exported to .humaradial files. A damaged file is kept aside and the defaults are used.</summary>
public sealed class RadialStore
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public RadialStore() : this(HumaPaths.ModuleFolder("Radial")) { }

    /// <summary>A store in another folder (for tests).</summary>
    internal RadialStore(string folder) => Folder = folder;

    public string Folder { get; }
    public string FilePath => Path.Combine(Folder, "radial.json");

    public RadialSettings Load()
    {
        if (!File.Exists(FilePath)) return new RadialSettings().Normalize();
        try
        {
            return (JsonSerializer.Deserialize<RadialSettings>(File.ReadAllText(FilePath), Json) ?? new RadialSettings()).Normalize();
        }
        catch (Exception ex)
        {
            var broken = Path.Combine(Folder, $"radial.broken {DateTime.Now:yyyy-MM-dd HH-mm-ss}.json");
            Log.Error($"The radial menu's settings could not be read; they were kept as {broken}", ex);
            try { File.Copy(FilePath, broken, overwrite: true); }
            catch (Exception copy) { Log.Error("Could not keep the unreadable radial menu settings", copy); }
            return new RadialSettings().Normalize();
        }
    }

    public void Save(RadialSettings settings)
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
            Log.Error("Saving the radial menu's settings failed", ex);
        }
    }

    /// <summary>The menus as a file to share (no usage, no settings of this PC).</summary>
    public static string Export(IEnumerable<RadialMenu> menus) => JsonSerializer.Serialize(new MenuFile { Menus = menus.Select(m => m.Copy()).ToList() }, Json);

    /// <summary>Menus from a shared file; null if it isn't one.</summary>
    public static List<RadialMenu>? Import(string text)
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
        public const string Kind = "HUMA radial menus";
        public string Format { get; set; } = Kind;
        public List<RadialMenu> Menus { get; set; } = new();
    }
}

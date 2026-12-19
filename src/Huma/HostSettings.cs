using System.IO;
using System.Text.Json;

namespace Huma;

/// <summary>
/// HUMA's own settings (huma.json, next to the modules' settings): which modules are on. Each module
/// keeps its own settings file.
/// </summary>
internal sealed class HostSettings
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Module id → on. A module missing here is on (new modules start on), unless it's one that starts off.</summary>
    public Dictionary<string, bool> Modules { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The splash screen while HDE starts.</summary>
    public bool SplashScreen { get; set; } = true;

    /// <summary>The interface's language, as last chosen (the Gardens module has the choice): known here before any module starts.</summary>
    public string Language { get; set; } = Loc.Automatic;

    /// <summary>Look for a new version of HDE once a day (Updates).</summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>When it was last looked for (UTC).</summary>
    public DateTime? LastUpdateCheck { get; set; }

    /// <summary>The newest version already announced from the tray icon, so it's announced once.</summary>
    public string? AnnouncedVersion { get; set; }

    /// <summary>Answers in searches: sums, conversions, the web search and its engine.</summary>
    public Huma.Core.Answers.AnswerSettings Answers { get; set; } = new();

    /// <summary>Magic look, HDE's preview of an item: what shows it, and its key.</summary>
    public MagicLookSettings MagicLook { get; set; } = new();

    public static string FilePath { get; set; } = Path.Combine(HumaPaths.DataFolder, "huma.json");

    public bool IsOn(string id) => Modules.TryGetValue(id, out var on) ? on : !ModuleCatalog.OffAtFirst(id);

    public static HostSettings Load()
    {
        try
        {
            if (File.Exists(FilePath) && JsonSerializer.Deserialize<HostSettings>(File.ReadAllText(FilePath), Json) is { } loaded)
            {
                loaded.Modules = new Dictionary<string, bool>(loaded.Modules ?? new(), StringComparer.OrdinalIgnoreCase);
                loaded.Answers ??= new();
                loaded.Answers.CustomAddress ??= "";
                (loaded.MagicLook ??= new()).Normalize();
                return loaded;
            }
        }
        catch (Exception ex)
        {
            Log.Error($"Could not read {FilePath}; all modules are on", ex);
        }
        return new HostSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath + ".tmp", JsonSerializer.Serialize(this, Json));
            File.Move(FilePath + ".tmp", FilePath, overwrite: true);
        }
        catch (Exception ex)
        {
            Log.Error($"Could not save {FilePath}", ex);
        }
    }
}

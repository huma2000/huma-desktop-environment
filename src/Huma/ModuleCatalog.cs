using System.Reflection;

namespace Huma;

/// <summary>
/// The modules HUMA knows, and loading them. A module is an assembly next to Huma.exe marked with
/// <see cref="HumaModuleAttribute"/>; one that is off is never loaded, so it costs nothing.
/// </summary>
internal static class ModuleCatalog
{
    /// <param name="Id">The module's id (as <see cref="IHumaModule.Id"/>, and in huma.json).</param>
    /// <param name="Assembly">Its assembly's name.</param>
    /// <param name="DescriptionKey">What it is, in HUMA's strings (the settings' module list).</param>
    /// <param name="OffAtFirst">Off until the user turns it on (the others start on).</param>
    /// <param name="AsShell">Loaded when, and only when, HDE was started as the shell (<see cref="ShellMode"/>), whatever the settings say: not in the settings' module list.</param>
    public sealed record Entry(string Id, string Assembly, string DescriptionKey, bool OffAtFirst = false, bool AsShell = false);

    /// <summary>Every module, in the order they start (and stop in reverse).</summary>
    public static readonly Entry[] Known =
    {
        new("gardens", "Gardens", "HumaModuleGardens"),
        new("magicstart", "MagicStart", "HumaModuleStart"), // before the docks: their start buttons open it
        new("magicdesktops", "MagicDesktops", "HumaModuleMagicDesktops"),
        new("magicsets", "MagicSets", "HumaModuleMagicSets"), // before the docks: its app sets are actions they show
        new("magicdocks", "MagicDocks", "HumaModuleDocks"),
        new("magicwheel", "MagicWheel", "HumaModuleMagicWheel"), // after the docks: its window slice and commands are on offer to them as soon as they run
        new("quicksettings", "QuickSettings", "HumaModuleQuickSettings"),
        new("magicsnap", "MagicSnap", "HumaModuleMagicSnap"), // before the spells: its placements are commands for them
        new("spells", "Spells", "HumaModuleSpells"), // after the modules whose commands its spells run
        new("magictabs", "MagicTabs", "HumaModuleMagicTabs", OffAtFirst: true), // it changes how other programs' windows behave: only when asked
        new("magicdungeons", "MagicDungeons", "HumaModuleMagicDungeons", OffAtFirst: true), // its settings page; locking is the PC's (its guard), whether this is on or off
        new("shell", "Shell", "HumaModuleShell", AsShell: true), // last: the docks take Win+number, Win+T and Win+B before its keys
    };

    /// <summary>A module's name in the user's language: its description ("Name: what it does") up to the colon.</summary>
    public static string NameOf(string id) =>
        Known.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase)) is { } entry ? Loc.Get(entry.DescriptionKey).Split(':')[0] : id;

    /// <summary>The modules the user can turn on and off (Settings → HDE → Modules).</summary>
    public static IEnumerable<Entry> Choosable => Known.Where(e => !e.AsShell);

    /// <summary>Whether this run loads a module: as the settings say, or (the Shell module) as HDE was started.</summary>
    public static bool Wanted(Entry entry, HostSettings settings) => entry.AsShell ? ShellMode.Active : settings.IsOn(entry.Id);

    /// <summary>
    /// HDE as the shell: the system's own tray icons, in a process of their own
    /// (<c>Huma.exe --shell-services</c>). The Shell module's; loaded only in that process.
    /// </summary>
    public const string ShellServicesArgument = "--shell-services";

    public static int RunShellServices(string[] args)
    {
        var services = System.Reflection.Assembly.Load(new AssemblyName("Shell")).GetType("Shell.Services.ShellServices", throwOnError: true)!;
        return (int)services.GetMethod("Run", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, [args])!;
    }

    /// <summary>Whether a module is off until turned on (a module HDE doesn't know starts on).</summary>
    public static bool OffAtFirst(string id) => Known.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase))?.OffAtFirst == true;

    /// <summary>Loads the modules <paramref name="include"/> picks (all of them by default).</summary>
    public static IReadOnlyList<IHumaModule> Load(Func<Entry, bool>? include = null) => Each(include).ToList();

    /// <summary>The modules, each loaded only once it's asked for: a helper process stops at the module it belongs to.</summary>
    public static IEnumerable<IHumaModule> Each(Func<Entry, bool>? include = null)
    {
        foreach (var entry in Known.Where(e => include?.Invoke(e) ?? true))
        {
            IHumaModule? module = null;
            try
            {
                var assembly = System.Reflection.Assembly.Load(new AssemblyName(entry.Assembly));
                if (assembly.GetCustomAttribute<HumaModuleAttribute>() is { } mark && Activator.CreateInstance(mark.ModuleType) is IHumaModule made) module = made;
                else Log.Error($"{entry.Assembly} isn't a HUMA module");
            }
            catch (Exception ex)
            {
                Log.Error($"Loading the {entry.Id} module failed", ex);
            }
            if (module is not null) yield return module;
        }
    }
}

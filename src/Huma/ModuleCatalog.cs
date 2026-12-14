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
    public sealed record Entry(string Id, string Assembly, string DescriptionKey, bool OffAtFirst = false);

    /// <summary>Every module, in the order they start (and stop in reverse).</summary>
    public static readonly Entry[] Known =
    {
        new("jardines", "Jardines", "HumaModuleJardines"),
        new("start", "Start", "HumaModuleStart"), // before the docks: their start buttons open it
        new("desktops", "Desktops", "HumaModuleDesktops"), // before the docks: its app sets are actions they show
        new("docks", "Docks", "HumaModuleDocks"),
        new("radial", "Radial", "HumaModuleRadial"), // after the docks: its window slice and commands are on offer to them as soon as they run
        new("quicksettings", "QuickSettings", "HumaModuleQuickSettings"),
        new("groups", "Groups", "HumaModuleGroups", OffAtFirst: true), // it changes how other programs' windows behave: only when asked
    };

    /// <summary>Whether a module is off until turned on (a module HDE doesn't know starts on).</summary>
    public static bool OffAtFirst(string id) => Known.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase))?.OffAtFirst == true;

    /// <summary>Loads the modules <paramref name="include"/> picks (all of them by default).</summary>
    public static IReadOnlyList<IHumaModule> Load(Func<Entry, bool>? include = null)
    {
        var modules = new List<IHumaModule>();
        foreach (var entry in Known.Where(e => include?.Invoke(e) ?? true))
        {
            try
            {
                var assembly = System.Reflection.Assembly.Load(new AssemblyName(entry.Assembly));
                if (assembly.GetCustomAttribute<HumaModuleAttribute>() is not { } mark
                    || Activator.CreateInstance(mark.ModuleType) is not IHumaModule module)
                {
                    Log.Error($"{entry.Assembly} isn't a HUMA module");
                    continue;
                }
                modules.Add(module);
            }
            catch (Exception ex)
            {
                Log.Error($"Loading the {entry.Id} module failed", ex);
            }
        }
        return modules;
    }
}

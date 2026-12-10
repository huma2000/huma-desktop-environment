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
    public sealed record Entry(string Id, string Assembly, string DescriptionKey);

    /// <summary>Every module, in the order they start (and stop in reverse).</summary>
    public static readonly Entry[] Known =
    {
        new("jardines", "Jardines", "HumaModuleJardines"),
        new("start", "Start", "HumaModuleStart"), // before the docks: their start buttons open it
        new("docks", "Docks", "HumaModuleDocks"),
        new("radial", "Radial", "HumaModuleRadial"), // after the docks: its window slice and commands are on offer to them as soon as they run
    };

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

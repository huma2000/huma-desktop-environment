using System.Reflection;

namespace Huma;

/// <summary>
/// The modules HUMA knows, and loading the ones that are on. A module is an assembly next to
/// Huma.exe marked with <see cref="HumaModuleAttribute"/>; it's only loaded when it's on, so one
/// that is off costs nothing.
/// </summary>
internal static class ModuleCatalog
{
    /// <summary>The module assemblies, in the order they start (and stop in reverse).</summary>
    private static readonly string[] Known = { "Jardines" };

    public static IReadOnlyList<IHumaModule> Load()
    {
        var modules = new List<IHumaModule>();
        foreach (var name in Known)
        {
            try
            {
                var assembly = Assembly.Load(new AssemblyName(name));
                if (assembly.GetCustomAttribute<HumaModuleAttribute>() is not { } mark
                    || Activator.CreateInstance(mark.ModuleType) is not IHumaModule module)
                {
                    Log.Error($"{name} isn't a HUMA module");
                    continue;
                }
                modules.Add(module);
            }
            catch (Exception ex)
            {
                Log.Error($"Loading the {name} module failed", ex);
            }
        }
        return modules;
    }
}

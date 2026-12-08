using System.Resources;
using System.Runtime.CompilerServices;

namespace Jardines;

/// <summary>Registers the Jardines module's interface text with HUMA's <see cref="Loc"/> as soon as the module loads.</summary>
internal static class JardinesStrings
{
    [ModuleInitializer]
    internal static void Register() => Loc.AddStrings(new ResourceManager("Jardines.Resources.Strings", typeof(JardinesStrings).Assembly));
}

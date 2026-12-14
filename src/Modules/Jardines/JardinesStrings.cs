using System.Resources;
using System.Runtime.CompilerServices;

namespace Jardines;

/// <summary>Registers the Jardines module's interface text with HUMA's <see cref="Loc"/> as soon as the module loads.</summary>
internal static class JardinesStrings
{
    // On purpose in a library: the module's text must be there as soon as the module is loaded,
    // before any of its code asks for it (the host, the tests).
#pragma warning disable CA2255
    [ModuleInitializer]
    internal static void Register() => Loc.AddStrings(new ResourceManager("Jardines.Resources.Strings", typeof(JardinesStrings).Assembly));
#pragma warning restore CA2255
}

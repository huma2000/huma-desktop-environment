using System.Runtime.CompilerServices;

namespace Huma.Tests;

internal static class TestSetup
{
    /// <summary>
    /// The tests never write into the user's %APPDATA%\HUMA: errors they provoke on purpose go to
    /// a log of their own, and HUMA's folder points under %TEMP%.
    /// </summary>
    [ModuleInitializer]
    internal static void Prepare()
    {
        var folder = Path.Combine(Path.GetTempPath(), "huma-tests");
        HumaPaths.DataFolder = folder;
        Log.LogPath = Path.Combine(folder, "huma-tests.log");
        ThemeSpec.FilePath = Path.Combine(folder, "theme.json");
        HumaPaths.LegacyFolder = Path.Combine(folder, "legacy-jardines");
        // Never the user's own PowerToys settings.
        PowerToysShortcuts.Folder = Path.Combine(folder, "powertoys");
        PowerToysShortcuts.Packages = Path.Combine(folder, "packages");
    }
}

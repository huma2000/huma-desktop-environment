using System.Runtime.CompilerServices;

namespace MagicDesktops.Tests;

internal static class TestSetup
{
    /// <summary>The tests never write into the user's %APPDATA%\HUMA.</summary>
    [ModuleInitializer]
    internal static void Prepare()
    {
        var folder = Path.Combine(Path.GetTempPath(), "huma-tests");
        HumaPaths.DataFolder = folder;
        Log.LogPath = Path.Combine(folder, "magicdesktops-tests.log");
    }
}

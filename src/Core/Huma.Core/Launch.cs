using System.Diagnostics;

namespace Huma.Core;

/// <summary>
/// Starts Explorer or opens an item. The Process objects Process.Start returns hold a handle to the
/// new process until they're collected; Jardines never needs them, so they're released at once.
/// </summary>
public static class Launch
{
    /// <summary>explorer.exe (by full path) with these arguments. Quote paths: Explorer splits its arguments at commas and spaces.</summary>
    public static void Explorer(string arguments)
    {
        using var _ = Process.Start(DesktopPaths.Explorer, arguments);
    }

    /// <summary>Opens a file, folder or shell item the way double-clicking it in Explorer would.</summary>
    public static void Open(string path)
    {
        using var _ = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    /// <summary>Opens it as administrator: Windows asks first. Throws Win32Exception 1223 if the user says no.</summary>
    public static void OpenElevated(string path)
    {
        using var _ = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, Verb = "runas" });
    }
}

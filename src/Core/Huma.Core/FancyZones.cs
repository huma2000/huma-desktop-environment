using System.IO;
using System.Text.Json;

namespace Huma.Core;

/// <summary>
/// PowerToys FancyZones, seen from HDE: with its "Override Windows Snap" on, its keyboard hook takes
/// Win+arrows before HDE's hotkeys and uses its own zones. It has no way for other programs to use them.
/// </summary>
public static class FancyZones
{
    /// <summary>
    /// PowerToys FancyZones is running here but leaves Win+arrows to Windows: with its "Override
    /// Windows Snap" on, the keys would use its zones. Read from its settings file.
    /// </summary>
    public static bool CouldTakeKeys()
    {
        try
        {
            if (System.Diagnostics.Process.GetProcessesByName("PowerToys.FancyZones").Length == 0) return false;
            var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\PowerToys\FancyZones\settings.json");
            return File.Exists(file) && !Overrides(File.ReadAllText(file));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>Whether FancyZones' settings have "Override Windows Snap" on.</summary>
    public static bool Overrides(string settings)
    {
        try
        {
            using var json = JsonDocument.Parse(settings);
            return json.RootElement.TryGetProperty("properties", out var properties)
                   && properties.TryGetProperty("fancyzones_overrideSnapHotkeys", out var setting)
                   && setting.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.True;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>PowerToys' settings, at FancyZones' page.</summary>
    public static void OpenSettings()
    {
        var exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"PowerToys\PowerToys.exe");
        if (!File.Exists(exe)) exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"PowerToys\PowerToys.exe");
        if (!File.Exists(exe)) return;
        try
        {
            using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "--open-settings=FancyZones") { UseShellExecute = false })) { }
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            Log.Error("Opening PowerToys' settings failed", ex);
        }
    }
}

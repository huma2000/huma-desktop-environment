using Microsoft.Win32;

namespace Huma.Core;

/// <summary>Per-user "start with Windows" via the HKCU Run key.</summary>
public static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "HUMA";
    /// <summary>The entry Jardines 0.19 and older made.</summary>
    private const string LegacyValueName = "Jardines";

    public static bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is string || key?.GetValue(LegacyValueName) is string;
        }
    }

    /// <summary>
    /// When the entry is on but points somewhere else (the program moved), or is still Jardines'
    /// from before the upgrade, makes it HUMA's entry for this program.
    /// </summary>
    public static void Refresh()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            if (key?.GetValue(LegacyValueName) is string) Set(true);
            else if (key?.GetValue(ValueName) is string command && Environment.ProcessPath is { } exe
                && !command.Contains(exe, StringComparison.OrdinalIgnoreCase))
                Set(true);
        }
        catch (Exception ex)
        {
            Log.Error("Updating the start-with-Windows entry failed", ex);
        }
    }

    public static void Set(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) key.SetValue(ValueName, $"\"{Environment.ProcessPath}\"");
        else key.DeleteValue(ValueName, throwOnMissingValue: false);
        key.DeleteValue(LegacyValueName, throwOnMissingValue: false);
    }
}

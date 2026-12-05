using Microsoft.Win32;

namespace Jardines.Services;

/// <summary>
/// Jardines' entries in Windows' own right-click menus, for this user only (HKCU\Software\Classes):
/// "Configure Jardines" on the desktop background, and "Always put files like this in a garden…"
/// on desktop items. They are classic menu entries, so on Windows 11 they're under "Show more
/// options" (Shift+F10, or Shift+right-click). Written again at every start (the program may have
/// moved) and when the language changes; removed when turned off or uninstalled.
/// </summary>
internal static class ShellMenuEntries
{
    private const string Classes = @"Software\Classes";
    private const string SettingsVerb = @"DesktopBackground\Shell\Jardines.Settings";
    private const string FileRuleVerb = @"*\shell\Jardines.Rule";
    private const string FolderRuleVerb = @"Directory\shell\Jardines.Rule";

    public static void Apply(bool on)
    {
        try
        {
            if (!on || Environment.ProcessPath is not { } exe)
            {
                Remove();
                return;
            }
            Write(SettingsVerb, Loc.Get("DesktopMenuSettings"), exe, $"\"{exe}\" --settings", appliesTo: null);
            // Only on items that are on the desktop: rules sort the desktop, not other folders.
            var appliesTo = AppliesToFolders(DesktopPaths.UserDesktop, DesktopPaths.PublicDesktop);
            Write(FileRuleVerb, Loc.Get("RuleFromItemMenu"), exe, $"\"{exe}\" --rule \"%1\"", appliesTo);
            Write(FolderRuleVerb, Loc.Get("RuleFromItemMenu"), exe, $"\"{exe}\" --rule \"%1\"", appliesTo);
        }
        catch (Exception ex)
        {
            Log.Error("Updating Jardines' entries in the Windows menus failed", ex);
        }
    }

    public static void Remove()
    {
        foreach (var verb in new[] { SettingsVerb, FileRuleVerb, FolderRuleVerb })
        {
            try { Registry.CurrentUser.DeleteSubKeyTree($@"{Classes}\{verb}", throwOnMissingSubKey: false); }
            catch (Exception ex) { Log.Error($"Removing the menu entry {verb} failed", ex); }
        }
    }

    /// <summary>
    /// The Advanced Query Syntax condition Windows checks before showing a verb: the item's folder is
    /// one of these (exactly, so not their subfolders).
    /// </summary>
    internal static string AppliesToFolders(params string[] folders) =>
        string.Join(" OR ", folders.Where(f => !string.IsNullOrEmpty(f)).Select(f => f.TrimEnd('\\'))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(f => $"System.ItemFolderPathDisplay:=\"{f}\""));

    private static void Write(string verb, string text, string exe, string command, string? appliesTo)
    {
        using var key = Registry.CurrentUser.CreateSubKey($@"{Classes}\{verb}");
        key.SetValue("MUIVerb", text);
        key.SetValue("Icon", $"\"{exe}\",0");
        // One item at a time: the dialog is about one item.
        key.SetValue("MultiSelectModel", "Single");
        if (appliesTo is null) key.DeleteValue("AppliesTo", throwOnMissingValue: false);
        else key.SetValue("AppliesTo", appliesTo);
        using var cmd = key.CreateSubKey("command");
        cmd.SetValue("", command);
    }
}

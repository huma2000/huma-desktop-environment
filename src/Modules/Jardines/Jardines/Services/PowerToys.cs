using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows.Input;
using Microsoft.Win32;

namespace Jardines.Services;

/// <summary>
/// Microsoft PowerToys, when it is installed: its Command Palette can be Jardines' search (through
/// the Jardines extension) and its Peek can be the quick look. Everything here is read from
/// PowerToys' install folder, its own settings files and Windows' list of installed packages;
/// Jardines never changes PowerToys' settings. Nothing is cached: these are cheap file and registry
/// reads, and PowerToys can be installed, turned off or removed while Jardines runs.
/// </summary>
public static class PowerToys
{
    /// <summary>The Command Palette's Windows package (installed with PowerToys).</summary>
    public const string CommandPalettePackage = "Microsoft.CommandPalette";

    /// <summary>The Jardines extension's Windows package (see src/Modules/Jardines/Jardines.CommandPalette).</summary>
    public const string ExtensionPackage = "Jardines.CommandPalette";

    /// <summary>The extension's ID in its package manifest (part of the Command Palette's ID for it).</summary>
    public const string ExtensionId = "Jardines";

    /// <summary>The extension's search page: the command that a link opens with the typed text.</summary>
    public const string SearchCommandId = "Jardines.Search";

    /// <summary>The first PowerToys whose Peek takes several files on its command line (one before).</summary>
    public static readonly Version PeekTakesManyFrom = new(0, 102, 2933);

    private const string PackagesKey = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";

    // ------------------------------------------------------------ finding it

    /// <summary>PowerToys' folder: installed for this user, or for everyone. Null if it isn't installed.</summary>
    public static string? InstallFolder()
    {
        foreach (var root in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                 })
        {
            var folder = Path.Combine(root, "PowerToys");
            if (File.Exists(Path.Combine(folder, "PowerToys.exe"))) return folder;
        }
        return null;
    }

    public static bool IsInstalled => InstallFolder() is not null;

    /// <summary>PowerToys' version (from PowerToys.exe), if it is installed.</summary>
    public static Version? InstalledVersion()
    {
        if (InstallFolder() is not { } folder) return null;
        try
        {
            var info = FileVersionInfo.GetVersionInfo(Path.Combine(folder, "PowerToys.exe"));
            return new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>PowerToys' own settings folder (which tools are on, and each tool's options).</summary>
    private static string SettingsFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "PowerToys");

    private static string? ReadText(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path) : null; }
        catch { return null; }
    }

    /// <summary>
    /// Whether a PowerToys tool is turned on, from the "enabled" list in its general settings
    /// ("Peek", "CmdPal"…). A tool missing from the list, or a file that can't be read, counts as on:
    /// PowerToys turns its tools on by default.
    /// </summary>
    internal static bool ToolEnabled(string? settingsJson, string tool)
    {
        if (string.IsNullOrWhiteSpace(settingsJson)) return true;
        try
        {
            using var doc = JsonDocument.Parse(settingsJson);
            return !(doc.RootElement.TryGetProperty("enabled", out var enabled) && enabled.ValueKind == JsonValueKind.Object
                     && enabled.TryGetProperty(tool, out var on) && on.ValueKind == JsonValueKind.False);
        }
        catch (JsonException)
        {
            return true;
        }
    }

    private static bool ToolEnabled(string tool) => ToolEnabled(ReadText(Path.Combine(SettingsFolder, "settings.json")), tool);

    // ------------------------------------------------------------ Peek

    /// <summary>Peek's program, if PowerToys is installed.</summary>
    public static string? PeekExe() =>
        InstallFolder() is { } folder && Path.Combine(folder, "WinUI3Apps", "PowerToys.Peek.UI.exe") is var exe && File.Exists(exe) ? exe : null;

    /// <summary>Peek is installed and turned on in PowerToys.</summary>
    public static bool PeekAvailable => PeekExe() is not null && ToolEnabled("Peek");

    /// <summary>Peek's keys: its shortcut (as Jardines writes shortcuts, e.g. "Ctrl+Space") and whether Space alone starts it too.</summary>
    public sealed record PeekKeys(string Shortcut, bool SpaceToActivate);

    /// <summary>Peek's keys from its settings file; PowerToys' defaults when it can't be read.</summary>
    internal static PeekKeys ReadPeekKeys(string? peekSettingsJson)
    {
        var keys = new PeekKeys("Ctrl+Space", false);
        if (string.IsNullOrWhiteSpace(peekSettingsJson)) return keys;
        try
        {
            using var doc = JsonDocument.Parse(peekSettingsJson);
            if (!doc.RootElement.TryGetProperty("properties", out var p)) return keys;
            if (p.TryGetProperty("ActivationShortcut", out var shortcut) && ShortcutText(shortcut) is { } text) keys = keys with { Shortcut = text };
            if (p.TryGetProperty("EnableSpaceToActivate", out var space) && space.TryGetProperty("value", out var on))
                keys = keys with { SpaceToActivate = on.ValueKind == JsonValueKind.True };
        }
        catch (JsonException)
        {
        }
        return keys;
    }

    public static PeekKeys PeekShortcuts() => ReadPeekKeys(ReadText(Path.Combine(SettingsFolder, "Peek", "settings.json")));

    private static volatile PeekKeys? _cachedPeekKeys; // null: Peek isn't available
    private static long _cachedPeekKeysAt; // Environment.TickCount64 when read; 0: never
    private static int _refreshingPeekKeys;

    /// <summary>
    /// Peek's keys (null if Peek isn't available) for the desktop keyboard hook, which must answer at
    /// once: Windows drops a low-level hook that is slow. Read from disk at most every few seconds, on a
    /// worker thread; the hook gets the last reading meanwhile.
    /// </summary>
    public static PeekKeys? CachedPeekKeys()
    {
        var at = Interlocked.Read(ref _cachedPeekKeysAt);
        if (at == 0) RefreshPeekKeys(); // only if the warm-up hasn't run yet
        else if (Environment.TickCount64 - at > 5000) WarmPeekKeys();
        return _cachedPeekKeys;
    }

    /// <summary>Reads Peek's keys for <see cref="CachedPeekKeys"/> on a worker thread (unless that's already happening).</summary>
    public static void WarmPeekKeys()
    {
        if (Interlocked.Exchange(ref _refreshingPeekKeys, 1) != 0) return;
        Task.Run(() =>
        {
            try { RefreshPeekKeys(); }
            finally { Volatile.Write(ref _refreshingPeekKeys, 0); }
        });
    }

    private static void RefreshPeekKeys()
    {
        _cachedPeekKeys = PeekAvailable ? PeekShortcuts() : null;
        Interlocked.Exchange(ref _cachedPeekKeysAt, Math.Max(1, Environment.TickCount64));
    }

    /// <summary>
    /// A PowerToys shortcut ({"win":false,"ctrl":true,"alt":false,"shift":false,"code":32}) as
    /// Jardines writes shortcuts ("Ctrl+Space"). Null if it has no key.
    /// </summary>
    internal static string? ShortcutText(JsonElement shortcut)
    {
        if (shortcut.ValueKind != JsonValueKind.Object || !shortcut.TryGetProperty("code", out var code) || !code.TryGetInt32(out var vk) || vk <= 0)
            return null;
        bool On(string name) => shortcut.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
        var mods = (On("ctrl") ? Gestures.Mods.Ctrl : 0) | (On("win") ? Gestures.Mods.Win : 0) | (On("alt") ? Gestures.Mods.Alt : 0) | (On("shift") ? Gestures.Mods.Shift : 0);
        var key = KeyInterop.KeyFromVirtualKey(vk);
        if (key == Key.None) return null;
        var prefix = Gestures.FormatModifiers(mods);
        return prefix.Length > 0 ? prefix + "+" + key : key.ToString();
    }

    /// <summary>
    /// What to give Peek for a quick look at <paramref name="items"/>[<paramref name="index"/>]: that
    /// item first and the others after it in order (Peek's arrow keys then go through them as
    /// Jardines' own quick look does), only real files and folders. Older Peeks take one file only.
    /// Null if the item itself isn't a file or folder (the Recycle Bin, This PC…).
    /// </summary>
    internal static List<string>? PeekArguments(IReadOnlyList<string> items, int index, bool takesMany, Func<string, bool> exists)
    {
        if (index < 0 || index >= items.Count || !IsFileSystemPath(items[index]) || !exists(items[index])) return null;
        if (!takesMany) return new List<string> { items[index] };
        var list = new List<string>();
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[(index + i) % items.Count];
            if (IsFileSystemPath(item) && exists(item)) list.Add(item);
        }
        return list;
    }

    private static bool IsFileSystemPath(string path) => !path.StartsWith("::", StringComparison.Ordinal) && Path.IsPathFullyQualified(path);

    /// <summary>
    /// Opens Peek at <paramref name="items"/>[<paramref name="index"/>]. False if it can't (Peek
    /// missing or turned off, an item that isn't a file, or Peek failing to start): Jardines' own
    /// quick look shows it then. <paramref name="closed"/> runs (on the calling thread) once Peek is
    /// closed, e.g. to give the search box its keyboard back.
    /// </summary>
    public static bool TryPeek(IReadOnlyList<string> items, int index, Action? closed = null)
    {
        if (!PeekAvailable || PeekExe() is not { } exe) return false;
        var takesMany = InstalledVersion() is { } v && v >= PeekTakesManyFrom;
        if (PeekArguments(items, index, takesMany, p => File.Exists(p) || Directory.Exists(p)) is not { } paths) return false;
        // Windows' command line is limited to 32K characters: keep the items nearest to the selected one.
        var length = exe.Length + 3;
        var fitting = new List<string>();
        foreach (var p in paths)
        {
            length += p.Length + 3;
            if (length > 30_000) break;
            fitting.Add(p);
        }
        try
        {
            var start = new ProcessStartInfo(exe) { UseShellExecute = false };
            foreach (var p in fitting) start.ArgumentList.Add(p);
            var peek = Process.Start(start);
            if (peek is null) return false;
            if (closed is null)
            {
                peek.Dispose();
                return true;
            }
            var context = SynchronizationContext.Current;
            _ = peek.WaitForExitAsync().ContinueWith(_ =>
            {
                peek.Dispose();
                if (context is null) closed();
                else context.Post(_ => closed(), null);
            });
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Starting PowerToys Peek failed", ex);
            return false;
        }
    }

    // ------------------------------------------------------------ Command Palette

    /// <summary>The full name of a Windows package installed for this user (e.g. "Microsoft.CommandPalette_0.13…_x64__8wekyb3d8bbwe"), or null.</summary>
    public static string? InstalledPackage(string name)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PackagesKey);
            return key?.GetSubKeyNames().Where(n => n.StartsWith(name + "_", StringComparison.OrdinalIgnoreCase)).OrderByDescending(n => n, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>The package family name in a package's full name ("Name_Version_Arch_Resource_Hash" → "Name_Hash").</summary>
    internal static string? FamilyName(string? fullName)
    {
        if (fullName is null) return null;
        var parts = fullName.Split('_');
        return parts.Length == 5 ? parts[0] + "_" + parts[4] : null;
    }

    /// <summary>The Command Palette is installed for this user and turned on in PowerToys (if PowerToys is there).</summary>
    public static bool CommandPaletteAvailable => InstalledPackage(CommandPalettePackage) is not null && ToolEnabled("CmdPal");

    /// <summary>The Jardines extension is installed (Jardines' own package, for this user).</summary>
    public static bool ExtensionInstalled => InstalledPackage(ExtensionPackage) is not null;

    /// <summary>The Command Palette's own shortcut (e.g. "Win+Alt+Space"), from its settings; null if unknown.</summary>
    public static string? CommandPaletteShortcut()
    {
        if (FamilyName(InstalledPackage(CommandPalettePackage)) is not { } family) return null;
        var json = ReadText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", family, "LocalState", "settings.json"));
        if (json is null) return "Win+Alt+Space"; // never changed: the palette's default
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty("Hotkey", out var hotkey) ? ShortcutText(hotkey) : "Win+Alt+Space";
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The link that opens the Command Palette right on the Jardines page, with <paramref name="text"/>
    /// typed in it. The palette knows an extension as "&lt;app user model ID&gt;!&lt;extension ID&gt;".
    /// </summary>
    internal static string SearchLink(string extensionFamilyName, string? text)
    {
        var provider = Uri.EscapeDataString($"{extensionFamilyName}!App!{ExtensionId}");
        var link = $"x-cmdpal://commands/{provider}/{Uri.EscapeDataString(SearchCommandId)}";
        return string.IsNullOrEmpty(text) ? link : link + "?query=" + Uri.EscapeDataString(text);
    }

    /// <summary>Opens the Command Palette on the Jardines page. False if it or the extension isn't installed.</summary>
    public static bool TryOpenCommandPalette(string? text)
    {
        if (!CommandPaletteAvailable || FamilyName(InstalledPackage(ExtensionPackage)) is not { } family) return false;
        try
        {
            Launch.Open(SearchLink(family, text));
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Opening the Command Palette failed", ex);
            return false;
        }
    }

    // ------------------------------------------------------------ the Jardines extension

    /// <summary>The extension's files, shipped next to Jardines.exe (its manifest is AppxManifest.xml).</summary>
    public static string ExtensionFolder => Path.Combine(AppContext.BaseDirectory, "CommandPalette");

    /// <summary>A signed package of the extension, if one ships with Jardines (preferred over the loose files).</summary>
    public static string SignedExtensionPackage => Path.Combine(ExtensionFolder, "Jardines.CommandPalette.msix");

    /// <summary>The extension ships with this copy of Jardines.</summary>
    public static bool ExtensionShipped =>
        File.Exists(SignedExtensionPackage) || File.Exists(Path.Combine(ExtensionFolder, "AppxManifest.xml"));

    /// <summary>
    /// Windows' developer mode is on: unsigned packages can be registered from their files. Needed
    /// for the extension until it ships signed.
    /// </summary>
    public static bool DeveloperMode
    {
        get
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock");
                return key?.GetValue("AllowDevelopmentWithoutDevLicense") is int on && on != 0;
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>The extension can be installed here: it ships with Jardines, signed or (with developer mode) as files.</summary>
    public static bool CanInstallExtension => File.Exists(SignedExtensionPackage) || (ExtensionShipped && DeveloperMode);

    /// <summary>
    /// Installs the extension for this user (no admin): the signed package if there is one, otherwise
    /// its files are registered (developer mode). Runs Windows PowerShell's Appx commands, which wait
    /// for Windows to finish; the result is the error text, or null when it worked.
    /// </summary>
    public static Task<string?> InstallExtensionAsync() =>
        File.Exists(SignedExtensionPackage)
            ? RunPowerShellAsync("Add-AppxPackage -Path $env:JARDINES_PACKAGE -ForceApplicationShutdown", SignedExtensionPackage)
            : RunPowerShellAsync("Add-AppxPackage -Register $env:JARDINES_PACKAGE -ForceApplicationShutdown", Path.Combine(ExtensionFolder, "AppxManifest.xml"));

    /// <summary>Removes the extension for this user. The result is the error text, or null when it worked.</summary>
    public static Task<string?> RemoveExtensionAsync() =>
        RunPowerShellAsync("Get-AppxPackage -Name $env:JARDINES_PACKAGE | Remove-AppxPackage", ExtensionPackage);

    /// <summary>
    /// Runs a fixed PowerShell command; <paramref name="package"/> reaches it as $env:JARDINES_PACKAGE,
    /// never inside the command's text (PowerShell also takes ‘ ’ as quotes, so a folder name with a
    /// typographic apostrophe could otherwise end the string and run the rest as code).
    /// </summary>
    private static async Task<string?> RunPowerShellAsync(string command, string package)
    {
        try
        {
            var exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");
            var start = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
            };
            start.Environment["JARDINES_PACKAGE"] = package;
            foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", "$ErrorActionPreference='Stop'; " + command })
                start.ArgumentList.Add(a);
            using var process = Process.Start(start)!;
            var error = process.StandardError.ReadToEndAsync();
            await process.StandardOutput.ReadToEndAsync();
            await process.WaitForExitAsync();
            var text = (await error).Trim();
            if (process.ExitCode == 0) return null;
            Log.Error($"PowerShell failed ({process.ExitCode}): {command}\n{text}");
            return string.IsNullOrEmpty(text) ? $"exit code {process.ExitCode}" : FirstLines(text);
        }
        catch (Exception ex)
        {
            Log.Error($"PowerShell failed: {command}", ex);
            return ex.Message;
        }
    }

    private static string FirstLines(string text) => string.Join("\n", text.Split('\n').Take(4)).Trim();

    private const string JardinesKey = @"Software\Jardines";

    /// <summary>Writes where Jardines.exe is (HKCU\Software\Jardines, ExePath), for the extension's "Start Jardines".</summary>
    public static void RememberExePath()
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(JardinesKey);
            var exe = Environment.ProcessPath;
            if (exe is not null && !Equals(key.GetValue("ExePath"), exe)) key.SetValue("ExePath", exe);
        }
        catch (Exception ex)
        {
            Log.Error("Writing Jardines' path for the extension failed", ex);
        }
    }

    /// <summary>On uninstall: removes the extension, if installed, and what Jardines wrote for it.</summary>
    public static void RemoveForUninstall()
    {
        try
        {
            if (ExtensionInstalled && RemoveExtensionAsync().Wait(TimeSpan.FromSeconds(60)) is false)
                Log.Error("Removing the Command Palette extension took too long");
            Registry.CurrentUser.DeleteSubKeyTree(JardinesKey, throwOnMissingSubKey: false);
        }
        catch (Exception ex)
        {
            Log.Error("Removing the Command Palette extension failed", ex);
        }
        StopExtension();
    }

    /// <summary>
    /// Ends the extension if the palette is running it from this copy's folder, so the installer can
    /// replace or remove its files. The palette starts it again the next time it is needed.
    /// </summary>
    public static void StopExtension()
    {
        var folder = Path.GetFullPath(ExtensionFolder).TrimEnd('\\') + "\\";
        foreach (var process in Process.GetProcessesByName(ExtensionPackage))
        {
            using (process)
            {
                try
                {
                    if (process.MainModule?.FileName is { } file && file.StartsWith(folder, StringComparison.OrdinalIgnoreCase))
                    {
                        process.Kill();
                        process.WaitForExit(5000);
                    }
                }
                catch (Exception ex)
                {
                    Log.Error("Stopping the Command Palette extension failed", ex);
                }
            }
        }
    }

    // ------------------------------------------------------------ getting PowerToys

    /// <summary>PowerToys' page in the Microsoft Store.</summary>
    public const string StoreLink = "ms-windows-store://pdp/?ProductId=XP89DCGQ3K6VLD";

    /// <summary>winget, the Windows package manager (part of the App Installer on Windows 10 and 11), if it is there.</summary>
    public static string? WingetExe()
    {
        var exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "winget.exe");
        return File.Exists(exe) ? exe : null;
    }

    /// <summary>
    /// Installs PowerToys with winget in a window of its own (its progress and any question show
    /// there), or opens its Microsoft Store page if winget isn't there. The task ends when winget is
    /// done (true: it says it worked) or at once for the Store (false).
    /// </summary>
    public static async Task<bool> InstallAsync()
    {
        if (WingetExe() is not { } winget)
        {
            try { Launch.Open(StoreLink); }
            catch (Exception ex) { Log.Error("Opening the Microsoft Store failed", ex); }
            return false;
        }
        try
        {
            var start = new ProcessStartInfo(winget) { UseShellExecute = true };
            foreach (var a in new[] { "install", "--id", "Microsoft.PowerToys", "--exact", "--source", "winget", "--accept-package-agreements", "--accept-source-agreements" })
                start.ArgumentList.Add(a);
            using var process = Process.Start(start)!;
            await process.WaitForExitAsync();
            return process.ExitCode == 0;
        }
        catch (Exception ex)
        {
            Log.Error("Installing PowerToys with winget failed", ex);
            try { Launch.Open(StoreLink); }
            catch { /* nothing more to try */ }
            return false;
        }
    }
}

using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace Huma.Core;

/// <summary>
/// PowerToys' Command Palette and HUMA's extension for it (the "Huma.CommandPalette" package, which has the
/// gardens' page and HUMA's page): whether they're installed, and opening the palette on a page.
/// Read from Windows' list of packages and PowerToys' own settings file; nothing is changed or
/// cached (cheap reads, and PowerToys can come and go while HUMA runs).
/// </summary>
public static class CommandPalette
{
    /// <summary>The Command Palette's Windows package (installed with PowerToys).</summary>
    public const string Package = "Microsoft.CommandPalette";

    /// <summary>The extension's Windows package (src/Huma.CommandPalette).</summary>
    public const string ExtensionPackage = "Huma.CommandPalette";

    /// <summary>The extension's ID in its package manifest (part of the palette's ID for it).</summary>
    public const string ExtensionId = "Huma";

    /// <summary>The extension's pages: the gardens' search, and HUMA's (commands, settings, docks, widgets…).</summary>
    public const string GardensPage = "Gardens.Search", HumaPage = "Huma.Search";

    private const string PackagesKey = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";

    /// <summary>The full name of a Windows package installed for this user ("Name_Version_Arch__Hash"), or null.</summary>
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
    public static string? FamilyName(string? fullName)
    {
        if (fullName is null) return null;
        var parts = fullName.Split('_');
        return parts.Length == 5 ? parts[0] + "_" + parts[4] : null;
    }

    /// <summary>PowerToys' own settings folder (which tools are on, and each tool's options).</summary>
    public static string PowerToysSettingsFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "PowerToys");

    /// <summary>
    /// Whether a PowerToys tool is turned on, from the "enabled" list in its general settings
    /// ("Peek", "CmdPal"…). A tool missing from the list, or a file that can't be read, counts as on:
    /// PowerToys turns its tools on by default.
    /// </summary>
    public static bool ToolEnabled(string? settingsJson, string tool)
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

    public static bool ToolEnabled(string tool)
    {
        string? json;
        try
        {
            var path = Path.Combine(PowerToysSettingsFolder, "settings.json");
            json = File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch
        {
            json = null;
        }
        return ToolEnabled(json, tool);
    }

    /// <summary>The Command Palette is installed for this user and turned on in PowerToys.</summary>
    public static bool Available => InstalledPackage(Package) is not null && ToolEnabled("CmdPal");

    /// <summary>HUMA's extension is installed for this user.</summary>
    public static bool ExtensionInstalled => InstalledPackage(ExtensionPackage) is not null;

    /// <summary>The palette and the extension are both there: HUMA's pages can be opened.</summary>
    public static bool Ready => Available && ExtensionInstalled;

    /// <summary>
    /// The link that opens the palette on one of the extension's pages (<paramref name="page"/>),
    /// with <paramref name="text"/> typed. The palette knows an extension as "&lt;app user model ID&gt;!&lt;extension ID&gt;".
    /// </summary>
    public static string Link(string extensionFamilyName, string page, string? text)
    {
        var provider = Uri.EscapeDataString($"{extensionFamilyName}!App!{ExtensionId}");
        var link = $"x-cmdpal://commands/{provider}/{Uri.EscapeDataString(page)}";
        return string.IsNullOrEmpty(text) ? link : link + "?query=" + Uri.EscapeDataString(text);
    }

    /// <summary>Opens the palette on one of the extension's pages. False if it or the extension isn't installed.</summary>
    public static bool TryOpen(string page, string? text)
    {
        if (!Available || FamilyName(InstalledPackage(ExtensionPackage)) is not { } family) return false;
        try
        {
            Launch.Open(Link(family, page, text));
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Opening the Command Palette failed", ex);
            return false;
        }
    }

    // ------------------------------------------------------------ installing the extension

    /// <summary>The extension's files, shipped next to Huma.exe (its manifest is AppxManifest.xml).</summary>
    public static string ExtensionFolder => Path.Combine(AppContext.BaseDirectory, "CommandPalette");

    /// <summary>A signed package of the extension, if one ships with HUMA (preferred over the loose files).</summary>
    public static string SignedExtensionPackage => Path.Combine(ExtensionFolder, "Huma.CommandPalette.msix");

    /// <summary>The extension's package, not signed: HDE signs it on this PC to install it (<see cref="ExtensionSigning"/>).</summary>
    public static string UnsignedExtensionPackage => Path.Combine(ExtensionFolder, "Huma.CommandPalette.unsigned.msix");

    /// <summary>The extension's loose files (registered with developer mode).</summary>
    private static string ExtensionManifest => Path.Combine(ExtensionFolder, "AppxManifest.xml");

    /// <summary>The extension ships with this copy of HUMA.</summary>
    public static bool ExtensionShipped =>
        File.Exists(SignedExtensionPackage) || File.Exists(UnsignedExtensionPackage) || File.Exists(ExtensionManifest);

    /// <summary>Installing it signs it on this PC first, which asks for permission once.</summary>
    public static bool InstallSignsHere => Way == ExtensionWay.SignHere;

    /// <summary>How the extension gets installed here, if it can be.</summary>
    internal enum ExtensionWay { None, Signed, Files, SignHere }

    private static ExtensionWay Way => ChooseWay(File.Exists(SignedExtensionPackage), File.Exists(UnsignedExtensionPackage),
        File.Exists(ExtensionManifest) && DeveloperMode && CanWrite(ExtensionFolder));

    /// <summary>
    /// The signed package first; then the loose files, but only with developer mode and where this user can
    /// write, since Windows keeps the registration's files next to them (not in Program Files, where HDE is
    /// installed: "Creating the package metadata directory … failed", 0x80070005); else signed on this PC.
    /// </summary>
    internal static ExtensionWay ChooseWay(bool signed, bool unsigned, bool files) =>
        signed ? ExtensionWay.Signed : files ? ExtensionWay.Files : unsigned ? ExtensionWay.SignHere : ExtensionWay.None;

    /// <summary>This user can make files in <paramref name="folder"/>.</summary>
    internal static bool CanWrite(string folder)
    {
        try
        {
            using var probe = new FileStream(Path.Combine(folder, $".huma-write-{Guid.NewGuid():N}"), FileMode.CreateNew,
                FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            return true;
        }
        catch
        {
            return false;
        }
    }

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

    /// <summary>The extension can be installed here: signed, signed on this PC, or (with developer mode) as files.</summary>
    public static bool CanInstallExtension => Way != ExtensionWay.None;

    /// <summary>
    /// Installs the extension for this user: the signed package if there is one; with developer mode,
    /// its files are registered where they can be; otherwise its package is signed on this PC first (asking for
    /// permission once, see <see cref="ExtensionSigning"/>). Runs Windows PowerShell's Appx commands,
    /// which wait for Windows to finish; the result is the error text, or null when it worked.
    /// </summary>
    public static Task<string?> InstallExtensionAsync() => Way switch
    {
        ExtensionWay.Signed => RunPowerShellAsync("Add-AppxPackage -Path $env:HUMA_PACKAGE -ForceApplicationShutdown", SignedExtensionPackage),
        ExtensionWay.Files => RunPowerShellAsync("Add-AppxPackage -Register $env:HUMA_PACKAGE -ForceApplicationShutdown", ExtensionManifest),
        _ => InstallSignedHereAsync(UnsignedExtensionPackage),
    };

    /// <summary>Signs a copy of the package on this PC, trusts its certificate, installs it and deletes the copy.</summary>
    internal static async Task<string?> InstallSignedHereAsync(string unsignedPackage)
    {
        var copy = Path.Combine(Path.GetTempPath(), $"HUMA-extension-{Guid.NewGuid():N}.msix");
        try
        {
            byte[] certificate;
            try
            {
                File.Copy(unsignedPackage, copy);
                certificate = await Task.Run(() => ExtensionSigning.SignWithNewCertificate(copy));
            }
            catch (Exception ex)
            {
                Log.Error("Signing the Command Palette extension failed", ex);
                return ex.Message;
            }
            if (await ExtensionSigning.TrustAsync(certificate) is { } error) return error;
            return await RunPowerShellAsync("Add-AppxPackage -Path $env:HUMA_PACKAGE -ForceApplicationShutdown", copy);
        }
        finally
        {
            try { File.Delete(copy); } catch { }
        }
    }

    /// <summary>Removes the extension for this user. The result is the error text, or null when it worked.</summary>
    public static Task<string?> RemoveExtensionAsync() =>
        RunPowerShellAsync("Get-AppxPackage -Name $env:HUMA_PACKAGE | Remove-AppxPackage", ExtensionPackage);

    /// <summary>
    /// Runs a fixed PowerShell command; <paramref name="package"/> reaches it as $env:HUMA_PACKAGE,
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
            start.Environment["HUMA_PACKAGE"] = package;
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

    /// <summary>On uninstall: removes the extension, if installed.</summary>
    public static void RemoveForUninstall()
    {
        try
        {
            if (ExtensionInstalled && RemoveExtensionAsync().Wait(TimeSpan.FromSeconds(60)) is false)
                Log.Error("Removing the Command Palette extension took too long");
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
}

using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Threading;

namespace Huma;

/// <summary>
/// New versions of HDE: the newest release on GitHub, looked for at most once a day (off with a
/// setting), shown in the settings and once from the tray icon, and installed only when asked
/// (its installer, which closes HDE, replaces it and offers to start it again; settings stay).
/// Nothing is sent but the request itself.
/// </summary>
internal static class Updates
{
    /// <summary>A release: its version, what's new, its page, and its installer (null if it has none for this PC).</summary>
    public sealed record Release(Version Version, string Notes, string Page, string? Installer, string? InstallerSha256);

    public const string Repository = "huma2000/huma-desktop-environment";
    private const string LatestUrl = "https://api.github.com/repos/" + Repository + "/releases/latest";
    private static readonly TimeSpan Every = TimeSpan.FromDays(1);
    private static readonly HttpClient Http = MakeClient();

    private static HostSettings? _settings;
    private static DispatcherTimer? _timer;

    /// <summary>The newest release found that is newer than this HDE; null if none (or not looked yet).</summary>
    public static Release? Available { get; private set; }

    /// <summary>GitHub said there are no releases (none published yet, or the project isn't public).</summary>
    public static bool NoReleases { get; private set; }

    /// <summary>Why the last look failed; null if it worked.</summary>
    public static string? LastError { get; private set; }

    /// <summary>Raised (on the UI thread) when <see cref="Available"/> or <see cref="LastError"/> changes.</summary>
    public static event Action? Changed;

    /// <summary>This HDE's version (major.minor.build).</summary>
    public static Version Current { get; } = Trim(typeof(Updates).Assembly.GetName().Version ?? new Version(0, 0));

    /// <summary>Starts looking, a few minutes after HDE starts and then each hour for whether a day has passed.</summary>
    public static void Start(Dispatcher dispatcher, HostSettings settings)
    {
        _settings = settings;
        _timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMinutes(3) };
        _timer.Tick += async (_, _) =>
        {
            _timer.Interval = TimeSpan.FromHours(1);
            if (Due(settings.CheckForUpdates, settings.LastUpdateCheck, DateTime.UtcNow)) await CheckAsync(announce: true);
        };
        _timer.Start();
    }

    public static void Stop()
    {
        _timer?.Stop();
        _timer = null;
    }

    /// <summary>Whether to look now: on, and never looked or a day ago (or the clock went back).</summary>
    public static bool Due(bool on, DateTime? last, DateTime now) => on && (last is not { } then || now - then >= Every || then > now);

    /// <summary>
    /// Looks for a newer release now. <paramref name="announce"/>: a notification from the tray
    /// icon if one is found that wasn't announced or skipped before.
    /// </summary>
    public static async Task CheckAsync(bool announce)
    {
        var settings = _settings;
        try
        {
            using var response = await Http.GetAsync(LatestUrl);
            NoReleases = response.StatusCode == System.Net.HttpStatusCode.NotFound; // none published (or the project isn't public)
            if (NoReleases) Available = null;
            else
            {
                response.EnsureSuccessStatusCode();
                var latest = Parse(await response.Content.ReadAsStringAsync());
                Available = latest is not null && latest.Version > Current ? latest : null;
            }
            LastError = null;
            if (settings is not null)
            {
                settings.LastUpdateCheck = DateTime.UtcNow;
                settings.Save();
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            LastError = ex.Message;
            Log.Error("Looking for a new version failed", ex);
        }
        Changed?.Invoke();
        if (announce && Available is { } found && settings is not null && settings.AnnouncedVersion != found.Version.ToString())
        {
            settings.AnnouncedVersion = found.Version.ToString();
            settings.Save();
            HumaTray.ShowBalloon(Loc.Format("HumaUpdateBalloon", found.Version), () => HumaSettings.Open(SettingsWindow.HdePageId));
        }
    }

    /// <summary>
    /// GitHub's answer about a release: its tag ("v0.33.0"), notes, page, and the installer for
    /// 64-bit Windows among its files (with its SHA-256 if GitHub gives one). Null for a draft, a
    /// pre-release or a tag that isn't a version.
    /// </summary>
    public static Release? Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (Bool(root, "draft") || Bool(root, "prerelease")) return null;
        if (ParseVersion(Text(root, "tag_name")) is not { } version) return null;
        string? installer = null, sha = null;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                var name = Text(asset, "name");
                var url = Text(asset, "browser_download_url");
                if (name is null || url is null || !name.EndsWith("-x64.msi", StringComparison.OrdinalIgnoreCase)
                    || !url.StartsWith("https://github.com/" + Repository + "/", StringComparison.OrdinalIgnoreCase)) continue;
                installer = url;
                var digest = Text(asset, "digest");
                sha = digest is not null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest[7..].ToLowerInvariant() : null;
                break;
            }
        }
        var page = Text(root, "html_url");
        if (page is null || !page.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase)) page = $"https://github.com/{Repository}/releases";
        return new Release(version, (Text(root, "body") ?? "").Trim(), page, installer, sha);
    }

    /// <summary>"v0.33", "0.33.1", "HUMA-0.33.1" → the version; null if it isn't one.</summary>
    public static Version? ParseVersion(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;
        var start = tag.IndexOfAny("0123456789".ToCharArray());
        if (start < 0) return null;
        var text = tag[start..];
        var end = text.IndexOfAny(new[] { '-', '+', ' ' });
        if (end >= 0) text = text[..end];
        if (!text.Contains('.')) text += ".0";
        return System.Version.TryParse(text, out var parsed) ? Trim(parsed) : null;
    }

    private static Version Trim(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));

    /// <summary>
    /// Downloads the release's installer and starts it (Windows asks for permission; the installer
    /// closes HDE). Returns an error message, or null when the installer started.
    /// </summary>
    public static async Task<string?> InstallAsync(Release release, IProgress<double>? progress = null)
    {
        if (release.Installer is null) return Loc.Get("HumaUpdateNoInstaller");
        if (release.InstallerSha256 is not { } expected) return Loc.Get("HumaUpdateUnchecked"); // nothing to check the download against
        try
        {
            var folder = Path.Combine(Path.GetTempPath(), "HUMA-update");
            Directory.CreateDirectory(folder);
            foreach (var old in Directory.GetFiles(folder, "*.msi")) TryDelete(old);
            var file = Path.Combine(folder, $"HUMA-{release.Version}-x64.msi");
            using (var response = await Http.GetAsync(release.Installer, HttpCompletionOption.ResponseHeadersRead))
            {
                response.EnsureSuccessStatusCode();
                var total = response.Content.Headers.ContentLength;
                await using var input = await response.Content.ReadAsStreamAsync();
                await using var output = File.Create(file);
                var buffer = new byte[81920];
                long done = 0;
                int read;
                while ((read = await input.ReadAsync(buffer)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read));
                    done += read;
                    if (total > 0) progress?.Report((double)done / total.Value);
                }
            }
            // Held open from the check on, so nobody can change, replace or delete what was checked. It's let go
            // when the installer ends or closes HDE; by then Windows Installer has the file open itself.
            var held = await Task.Run(() => OpenChecked(file, expected, Signature.SignerOf(Environment.ProcessPath!)));
            if (held is null)
            {
                TryDelete(file);
                return Loc.Get("HumaUpdateBadDownload");
            }
            try
            {
                var msiexec = Path.Combine(Environment.SystemDirectory, "msiexec.exe");
                var installer = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(msiexec) { ArgumentList = { "/i", file }, UseShellExecute = true });
                _ = LetGo(installer, held);
            }
            catch
            {
                held.Dispose();
                throw;
            }
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Log.Error("Installing the new version failed", ex);
            return ex.Message;
        }
    }

    /// <summary>HDE's installer, whatever its version (installer/Package.wxs: kept in step by a test).</summary>
    public const string UpgradeCode = "{6E0B5E7C-3C59-4B7C-9D8E-2B1A4F8C5D31}", Manufacturer = "huma2000";

    /// <summary>
    /// The downloaded installer, open so that others can only read it, if it's the release's: its
    /// SHA-256, and, when this HDE is signed (<paramref name="signer"/>), signed by the same and HDE's
    /// own installer (its upgrade code and maker). A signer's name isn't enough alone: the SignPath
    /// Foundation's, which signs HDE, signs other projects' installers too. Null if not.
    /// </summary>
    internal static FileStream? OpenChecked(string file, string sha256, string? signer)
    {
        var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            var actual = Convert.ToHexString(SHA256.HashData(stream));
            if (actual.Equals(sha256, StringComparison.OrdinalIgnoreCase) && (signer is null || (Signature.SignerOf(file) == signer && IsHdes(file)))) return stream;
            Log.Error("The new version's installer isn't the release's, or isn't signed as this HDE is, or isn't HDE's; it wasn't started");
        }
        catch
        {
            stream.Dispose();
            throw;
        }
        stream.Dispose();
        return null;
    }

    /// <summary>Whether an installer says it's HDE's: its upgrade code and its maker.</summary>
    internal static bool IsHdes(string msi) =>
        string.Equals(Signature.InstallerProperty(msi, "UpgradeCode"), UpgradeCode, StringComparison.OrdinalIgnoreCase)
        && Signature.InstallerProperty(msi, "Manufacturer") == Manufacturer;

    private static async Task LetGo(System.Diagnostics.Process? installer, FileStream held)
    {
        using (held)
        using (installer)
        {
            try { if (installer is not null) await installer.WaitForExitAsync(); }
            catch (Exception ex) { Log.Error("Waiting for the installer failed", ex); }
        }
    }

    private static void TryDelete(string file)
    {
        try { File.Delete(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static HttpClient MakeClient()
    {
        var http = NetworkAccess.Client(NetworkUse.Updates, TimeSpan.FromMinutes(5)); // the installer is read as it comes, not kept in memory
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return http;
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool Bool(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
}

using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Huma.Core.Native;

public enum PhoneItemKind { Message, Call, Notification }

/// <summary>A message, call or app's notification Phone Link told of, and what opens it there.</summary>
public sealed record PhoneItem(long Id, PhoneItemKind Kind, string Title, string Text, DateTime When, string Url);

/// <summary>One of the recent things on Phone Link's card in the Start menu (a notification, a photo), with its picture (PNG or JPEG).</summary>
public sealed record PhoneRecent(string Title, string Detail, string Url, byte[]? Picture);

/// <summary>Phone Link's card in the Start menu: the phone's name, how it's connected (in Phone Link's words), its battery, recent things.</summary>
public sealed record PhoneCard(string? Name, string? Status, int? Battery, string? ScreenUrl, IReadOnlyList<PhoneRecent> Recent);

public sealed record PhoneReading(bool Installed, PhoneCard? Card, int Unread, IReadOnlyList<PhoneItem> Items)
{
    public int Count(PhoneItemKind kind) => Items.Count(i => i.Kind == kind);
}

/// <summary>
/// The phone, as Windows' Phone Link tells of it. It has no interface for other programs, and its own
/// databases are encrypted (HDE leaves them alone), so this is what it gives Windows to show: its
/// notifications (while they're in Windows' list, <see cref="ToastStore"/>), the number on its taskbar
/// button, and its card in the Start menu. Undocumented: whatever isn't there is left out. Nothing is
/// sent anywhere, nor kept but which messages were read (<see cref="PhoneRead"/>). Off the UI thread.
/// </summary>
public static partial class PhoneLink
{
    public const string Family = "Microsoft.YourPhone_8wekyb3d8bbwe", Messages = "ms-phone:messages", Calls = "ms-phone:calling",
        Photos = "ms-phone:photos", SendFiles = "ms-phone:filetransfer", App = "ms-phone:";

    private static readonly string Package = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", Family);
    private static string CardPath => Path.Combine(Package, @"LocalState\StartMenu\StartMenuCompanion.json");
    private const int LargestCard = 4 * 1024 * 1024;

    private static PhoneReading? _last;
    private static string? _lastOf;

    /// <summary>What there is now; the last answer again if neither Windows' list nor the card was written since.</summary>
    public static PhoneReading Read()
    {
        if (!Directory.Exists(Package)) return new PhoneReading(false, null, 0, []);
        var of = string.Join("|", new[] { ToastStore.DatabasePath, ToastStore.DatabasePath + "-wal", CardPath }.Select(Stamp)) + "|" + PhoneRead.Version;
        if (_last is { } last && of == _lastOf) return last;
        var number = ToastStore.Badge(Family);
        var items = PhoneRead.Unread(ToastStore.Read(Family).Select(ToItem).OfType<PhoneItem>().OrderByDescending(i => i.When).ToList(), number);
        var read = new PhoneReading(true, ReadCard(), Math.Max(number?.Value ?? 0, items.Count), items);
        (_last, _lastOf) = (read, of);
        return read;
    }

    private static string Stamp(string path)
    {
        var file = new FileInfo(path);
        return file.Exists ? $"{file.Length}/{file.LastWriteTimeUtc.Ticks}" : "-";
    }

    /// <summary>Phone Link signs each kind with a name of its own: messages, calls, and each of the phone's apps. Others (setting it up) aren't the phone's.</summary>
    public static PhoneItem? ToItem(WindowsToast toast)
    {
        var name = toast.AppId[(toast.AppId.IndexOf('!') + 1)..];
        PhoneItemKind kind;
        if (name.StartsWith("YourPhoneMessages", StringComparison.OrdinalIgnoreCase)) kind = PhoneItemKind.Message;
        else if (name.StartsWith("YourPhoneCalling", StringComparison.OrdinalIgnoreCase)) kind = PhoneItemKind.Call;
        else if (name.StartsWith("YourPhoneNotifications", StringComparison.OrdinalIgnoreCase)) kind = PhoneItemKind.Notification;
        else return null;
        return new PhoneItem(toast.Id, kind, toast.Title, string.Join("\n", toast.Body), toast.Arrived.ToLocalTime(),
            Own(toast.Launch) ?? (kind == PhoneItemKind.Message ? Messages : kind == PhoneItemKind.Call ? Calls : App));
    }

    /// <summary>Only Phone Link's own addresses are opened.</summary>
    private static string? Own(string? url) => url is not null && url.StartsWith(App, StringComparison.OrdinalIgnoreCase) ? url : null;

    private static PhoneCard? ReadCard()
    {
        try
        {
            var file = new FileInfo(CardPath);
            if (!file.Exists || file.Length > LargestCard) return null;
            using var stream = new FileStream(CardPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return ParseCard(reader.ReadToEnd());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null; // being written: the next time
        }
    }

    /// <summary>
    /// The card (an Adaptive Card). Its words are in Phone Link's language, so things are told by where
    /// and what they are: the name is the first text, the status the first picture's tip after it, the
    /// battery a text that's a percentage, and recent things are those whose address says so.
    /// </summary>
    public static PhoneCard? ParseCard(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("body", out var body) || body.ValueKind != JsonValueKind.Array) return null;
            string? name = null, status = null, screen = null;
            int? battery = null;
            var recent = new List<PhoneRecent>();
            foreach (var part in body.EnumerateArray())
            {
                if (name is null && Text(part, "type") == "TextBlock") name = Text(part, "text");
                foreach (var e in Inside(part))
                {
                    if (name is not null && status is null && Text(e, "type") == "Image") status = Text(e, "tooltip");
                    if (battery is null && Text(e, "text") is { } text && Percentage().Match(text) is { Success: true } match) battery = Math.Clamp(int.Parse(match.Groups[1].Value), 0, 100);
                    if (!e.TryGetProperty("selectAction", out var action) || Own(Text(action, "url")) is not { } url) continue;
                    if (url.Contains("startScenarioId=recent_", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!e.TryGetProperty("columns", out var columns)) continue;
                        var texts = Inside(columns).Where(t => Text(t, "type") == "TextBlock").Select(t => Text(t, "text")).OfType<string>().ToList();
                        if (texts.Count > 0) recent.Add(new PhoneRecent(texts[0], texts.ElementAtOrDefault(1) ?? "", url, Picture(Inside(columns).Select(i => Text(i, "url")).FirstOrDefault(u => u?.StartsWith("data:image/") == true))));
                    }
                    else if (url.StartsWith("ms-phone:remoting", StringComparison.OrdinalIgnoreCase)) screen ??= url;
                }
            }
            return new PhoneCard(name, status, battery, screen, recent);
        }
        catch (JsonException)
        {
            return null; // half written, or another layout
        }
    }

    private static string? Text(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : null;

    /// <summary>The objects in <paramref name="e"/>, itself first, in order; not those of a recent thing's larger preview.</summary>
    private static IEnumerable<JsonElement> Inside(JsonElement e)
    {
        if (e.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in e.EnumerateArray())
                foreach (var found in Inside(child)) yield return found;
        }
        else if (e.ValueKind == JsonValueKind.Object)
        {
            yield return e;
            foreach (var property in e.EnumerateObject())
                if (property.Name is not ("preview" or "selectAction"))
                    foreach (var found in Inside(property.Value)) yield return found;
        }
    }

    private static byte[]? Picture(string? data)
    {
        if (data is null) return null;
        var at = data.IndexOf(";base64,", StringComparison.Ordinal);
        if (at < 0) return null;
        try { return Convert.FromBase64String(data[(at + 8)..]); }
        catch (FormatException) { return null; }
    }

    [GeneratedRegex(@"^\s*(\d{1,3})\s?%\s*$")] private static partial Regex Percentage();
}

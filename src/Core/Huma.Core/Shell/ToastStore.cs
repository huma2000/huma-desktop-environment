using System.IO;
using System.Runtime.InteropServices;
using System.Xml.Linq;

namespace Huma.Core.Native;

/// <summary>A button on a notification: its text, what it sends the program, and how (foreground, background, protocol, system).</summary>
public sealed record ToastAction(string Content, string Arguments, string ActivationType, string? InputId);

/// <summary>A box on a notification the user types into (or picks from), sent back with the button pressed.</summary>
public sealed record ToastInput(string Id, string Type, string PlaceHolder, IReadOnlyList<(string Id, string Content)> Choices);

/// <summary>
/// One of Windows' notifications ("toasts"), as the program sent it: who sent it, when, its texts,
/// pictures, buttons and boxes, and what clicking it sends back (<see cref="Launch"/>).
/// </summary>
public sealed record WindowsToast(
    long Id, string AppId, DateTime Arrived,
    string Title, IReadOnlyList<string> Body, string? Attribution,
    string? AppLogo, string? Hero, string? Image,
    string Launch, string ActivationType, string Scenario,
    IReadOnlyList<ToastAction> Actions, IReadOnlyList<ToastInput> Inputs);

/// <summary>
/// Windows' own list of notifications, read where Windows keeps it: an SQLite database in the user's
/// profile (<c>%LOCALAPPDATA%\Microsoft\Windows\Notifications\wpndatabase.db</c>), opened read-only
/// with the SQLite that comes with Windows (<c>winsqlite3.dll</c>). Undocumented, but it holds what
/// Windows' public listener doesn't hand out: the notification's XML with its launch arguments,
/// needed to activate the program as Windows does. Its IDs are the listener's (checked), so
/// Windows' listener removes them (the Shell module). Read when Explorer isn't showing them, and for
/// the phone's widget (Phone Link's only).
/// </summary>
public static class ToastStore
{
    public static string DatabasePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows\Notifications\wpndatabase.db");

    /// <summary>The notifications Windows keeps now, oldest first; empty if the database can't be read.</summary>
    /// <param name="family">Only those of this package (its family name); null: everyone's.</param>
    public static List<WindowsToast> Read(string? family = null)
    {
        var found = new List<WindowsToast>();
        Query("toast", family, (id, app, arrived, payload) =>
        {
            var when = arrived > 0 ? DateTime.FromFileTimeUtc(arrived) : DateTime.UtcNow;
            if (Parse(id, app, payload, when) is { } toast) found.Add(toast);
        });
        return found;
    }

    /// <summary>The number a package shows on its taskbar button, and since when (local time); null: none (or a symbol).</summary>
    public static (int Value, DateTime At)? Badge(string family)
    {
        (int Value, DateTime At)? most = null;
        Query("badge", family, (_, _, arrived, payload) =>
        {
            if (BadgeValue(payload) is { } value && value >= (most?.Value ?? 0)) most = (value, DateTime.FromFileTime(Math.Max(0, arrived)));
        });
        return most;
    }

    public static int? BadgeValue(string xml)
    {
        try
        {
            return int.TryParse((string?)Load(xml.TrimStart('\uFEFF')).Attribute("value"), out var value) ? Math.Max(0, value) : null;
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }
    }

    private static void Query(string type, string? family, Action<long, string, long, string> row)
    {
        var path = DatabasePath;
        if (!File.Exists(path)) return;
        if (sqlite3_open_v2("file:" + Uri.EscapeDataString(path).Replace("%5C", "/").Replace("%3A", ":") + "?mode=ro", out var db, 0x1 /* READONLY */ | 0x40 /* URI */, IntPtr.Zero) != 0)
        {
            sqlite3_close(db);
            return;
        }
        try
        {
            sqlite3_busy_timeout(db, 500); // Windows writes it now and then
            const string sql = "SELECT n.Id, h.PrimaryId, n.ArrivalTime, n.Payload FROM Notification n JOIN NotificationHandler h ON n.HandlerId = h.RecordId WHERE n.Type = ?1 AND (?2 IS NULL OR substr(h.PrimaryId, 1, length(?2) + 1) = (?2 || '!') COLLATE NOCASE) ORDER BY n.ArrivalTime";
            if (sqlite3_prepare16_v2(db, sql, -1, out var statement, IntPtr.Zero) != 0) return;
            try
            {
                sqlite3_bind_text16(statement, 1, type, -1, -1 /* it keeps a copy */);
                if (family is not null) sqlite3_bind_text16(statement, 2, family, -1, -1);
                while (sqlite3_step(statement) == 100 /* SQLITE_ROW */)
                {
                    var id = sqlite3_column_int64(statement, 0);
                    var app = Marshal.PtrToStringUni(sqlite3_column_text16(statement, 1)) ?? "";
                    var arrived = sqlite3_column_int64(statement, 2);
                    var size = sqlite3_column_bytes(statement, 3);
                    var blob = sqlite3_column_blob(statement, 3);
                    if (blob == IntPtr.Zero || size <= 0 || size > 256 * 1024) continue;
                    var bytes = new byte[size];
                    Marshal.Copy(blob, bytes, 0, size);
                    row(id, app, arrived, System.Text.Encoding.UTF8.GetString(bytes));
                }
            }
            finally
            {
                sqlite3_finalize(statement);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            Log.Error("Windows' SQLite isn't there: Windows' notifications can't be read", ex);
        }
        finally
        {
            sqlite3_close(db);
        }
    }

    /// <summary>XML read with DTDs refused: a notification's never needs one, and entities could make it huge.</summary>
    private static XElement Load(string xml)
    {
        using var reader = System.Xml.XmlReader.Create(new StringReader(xml), new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null });
        return XElement.Load(reader);
    }

    /// <summary>A notification's XML (ToastGeneric, or the older ToastText/ToastImageAndText templates); null if it isn't one.</summary>
    public static WindowsToast? Parse(long id, string appId, string xml, DateTime arrived)
    {
        XElement toast;
        try
        {
            toast = Load(xml.TrimStart('﻿'));
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }
        if (toast.Name.LocalName != "toast") return null;
        var binding = toast.Element("visual")?.Elements("binding").FirstOrDefault(b => (string?)b.Attribute("template") == "ToastGeneric")
            ?? toast.Element("visual")?.Elements("binding").FirstOrDefault();
        var texts = binding?.Elements("text").Where(t => (string?)t.Attribute("placement") != "attribution").Select(t => t.Value.Trim()).Where(t => t.Length > 0).ToList() ?? [];
        var attribution = binding?.Elements("text").FirstOrDefault(t => (string?)t.Attribute("placement") == "attribution")?.Value.Trim();
        string? Picture(Func<XElement, bool> which) => binding?.Elements("image").FirstOrDefault(which) is { } image ? LocalFile.Find((string?)image.Attribute("src")) : null;

        var actions = toast.Element("actions");
        var buttons = actions?.Elements("action")
            .Where(a => (string?)a.Attribute("placement") != "contextMenu")
            .Select(a => new ToastAction((string?)a.Attribute("content") ?? "", (string?)a.Attribute("arguments") ?? "",
                (string?)a.Attribute("activationType") ?? "foreground", (string?)a.Attribute("hint-inputId")))
            .Take(5).ToList() ?? [];
        var inputs = actions?.Elements("input")
            .Select(i => new ToastInput((string?)i.Attribute("id") ?? "", (string?)i.Attribute("type") ?? "text", (string?)i.Attribute("placeHolderContent") ?? "",
                i.Elements("selection").Select(s => ((string?)s.Attribute("id") ?? "", (string?)s.Attribute("content") ?? "")).ToList()))
            .Where(i => i.Id.Length > 0).Take(5).ToList() ?? [];

        return new WindowsToast(
            id, appId, arrived,
            texts.FirstOrDefault() ?? "", texts.Skip(1).ToList(), string.IsNullOrEmpty(attribution) ? null : attribution,
            Picture(i => (string?)i.Attribute("placement") is "appLogoOverride"),
            Picture(i => (string?)i.Attribute("placement") is "hero"),
            Picture(i => (string?)i.Attribute("placement") is null or "inline" or "image"),
            (string?)toast.Attribute("launch") ?? "", (string?)toast.Attribute("activationType") ?? "foreground", (string?)toast.Attribute("scenario") ?? "default",
            buttons, inputs);
    }

    [DllImport("winsqlite3.dll", CharSet = CharSet.Ansi)] private static extern int sqlite3_open_v2(string file, out IntPtr db, int flags, IntPtr vfs);
    [DllImport("winsqlite3.dll")] private static extern int sqlite3_busy_timeout(IntPtr db, int ms);
    [DllImport("winsqlite3.dll", CharSet = CharSet.Unicode)] private static extern int sqlite3_prepare16_v2(IntPtr db, string sql, int bytes, out IntPtr statement, IntPtr tail);
    [DllImport("winsqlite3.dll", CharSet = CharSet.Unicode)] private static extern int sqlite3_bind_text16(IntPtr statement, int index, string text, int bytes, nint destructor);
    [DllImport("winsqlite3.dll")] private static extern int sqlite3_step(IntPtr statement);
    [DllImport("winsqlite3.dll")] private static extern int sqlite3_finalize(IntPtr statement);
    [DllImport("winsqlite3.dll")] private static extern int sqlite3_close(IntPtr db);
    [DllImport("winsqlite3.dll")] private static extern IntPtr sqlite3_column_text16(IntPtr statement, int column);
    [DllImport("winsqlite3.dll")] private static extern long sqlite3_column_int64(IntPtr statement, int column);
    [DllImport("winsqlite3.dll")] private static extern IntPtr sqlite3_column_blob(IntPtr statement, int column);
    [DllImport("winsqlite3.dll")] private static extern int sqlite3_column_bytes(IntPtr statement, int column);
}

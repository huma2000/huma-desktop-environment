using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Huma.Core.Native;

/// <summary>
/// The icons <see cref="TrayService"/> knows, as programs' calls change them (kept apart from its
/// window to be tested). Not thread-safe: the service locks around it.
/// </summary>
internal sealed class TrayIconTable(Func<IntPtr, bool> isWindow, Func<IntPtr, string?> programOf)
{
    private const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETFOCUS = 3, NIM_SETVERSION = 4;
    private const uint NIF_MESSAGE = 0x1, NIF_ICON = 0x2, NIF_TIP = 0x4, NIF_STATE = 0x8, NIF_GUID = 0x20, NIF_SHOWTIP = 0x80;
    private const uint NIS_HIDDEN = 0x1;
    /// <summary>More than any desktop has: a program adding icons without end is turned down.</summary>
    private const int MostIcons = 512, MostIconsPerWindow = 64;

    private readonly Dictionary<string, NotificationIcon> _icons = new();
    /// <summary>Icons taken from a change, not added (yet): adding one is no mistake then.</summary>
    private readonly HashSet<string> _learned = new();
    /// <summary>Icons HUMA doesn't have whose programs were told so, with their windows: told once each.</summary>
    private readonly Dictionary<string, IntPtr> _told = new();
    private long _order;

    /// <summary>The icons, in the order they came.</summary>
    public IReadOnlyList<NotificationIcon> All => _icons.Values.OrderBy(i => i.Order).ToList();

    public NotificationIcon? this[string key] => _icons.GetValueOrDefault(key);

    private static string KeyOf(IntPtr window, uint id, Guid guid) => guid != Guid.Empty ? guid.ToString("B") : $"{(long)window:X}:{id}";

    /// <summary>An icon by its GUID, or by its window and number (one added with a GUID is known by those too).</summary>
    public NotificationIcon? Find(IntPtr window, uint id, Guid guid)
    {
        if (_icons.TryGetValue(KeyOf(window, id, guid), out var icon)) return icon;
        if (guid != Guid.Empty) return null;
        var same = _icons.Values.Where(i => i.Window == window && i.Id == id).Take(2).ToList();
        return same.Count == 1 ? same[0] : null;
    }

    private static Guid GuidOf(TrayService.NotifyData call) => (call.Flags & NIF_GUID) != 0 ? call.Guid : Guid.Empty;

    /// <summary>The call applied; whether it worked (as Explorer would answer), and whether anything shown changed.</summary>
    public bool Apply(TrayService.NotifyData call, out bool changed)
    {
        changed = false;
        var icon = Find(call.Window, call.Id, GuidOf(call));
        switch (call.Message)
        {
            case NIM_ADD:
                // There already: a mistake, unless it was only taken from a change, or its program closed
                // and this is the next one with the same GUID (closed ones are looked for every few seconds).
                if (icon is not null && !_learned.Contains(icon.Key) && isWindow(icon.Window)) return false;
                return changed = Add(call, icon);
            case NIM_MODIFY:
                if (icon is null) return false;
                var updated = Update(icon, call);
                _icons[icon.Key] = updated;
                // Programs send the same icon and tip again and again (every few seconds, some of them):
                // nothing to draw again then.
                changed = updated != icon;
                return true;
            case NIM_DELETE:
                if (icon is null) return false;
                Forget(icon.Key);
                return changed = true;
            case NIM_SETVERSION:
                if (icon is null || call.Version > 4) return false;
                _icons[icon.Key] = icon with { Version = call.Version };
                return changed = true;
            case NIM_SETFOCUS:
                return icon is not null;
            default:
                return false;
        }
    }

    /// <summary>
    /// A change Explorer took, to an icon HUMA doesn't know: it's taken from the change, if that has its
    /// picture. True: the program is to be told that it failed (once for an icon), as Explorer would
    /// after restarting; many programs then add their icon again, which tells HUMA its version too.
    /// </summary>
    public bool Missed(TrayService.NotifyData call, out bool changed)
    {
        changed = false;
        if (Find(call.Window, call.Id, GuidOf(call)) is not null) return false;
        var key = KeyOf(call.Window, call.Id, GuidOf(call));
        if ((call.Flags & NIF_ICON) != 0 && Add(call, null))
        {
            _learned.Add(key);
            // How it's told of clicks isn't known from a change; asking for the standard tip is version 4's.
            if ((call.Flags & NIF_SHOWTIP) != 0) _icons[key] = _icons[key] with { Version = 4 };
            changed = true;
        }
        return _told.Count < MostIcons && isWindow(call.Window) && _told.TryAdd(key, call.Window);
    }

    private bool Add(TrayService.NotifyData call, NotificationIcon? before)
    {
        if (call.Window == IntPtr.Zero || !isWindow(call.Window)) return false;
        if (before is null && (_icons.Count >= MostIcons || _icons.Values.Count(i => i.Window == call.Window) >= MostIconsPerWindow)) return false;
        var guid = GuidOf(call);
        var key = KeyOf(call.Window, call.Id, guid);
        var program = programOf(call.Window);
        var icon = new NotificationIcon
        {
            Key = key, Window = call.Window, Id = call.Id, Guid = guid, Program = program, Order = before?.Order ?? ++_order,
            Identity = guid != Guid.Empty ? guid.ToString("B") : $"{program?.ToLowerInvariant() ?? "?"}|{call.Id}",
        };
        if (before is not null) Forget(before.Key);
        _icons[key] = Update(icon, call);
        return true;
    }

    private void Forget(string key)
    {
        _icons.Remove(key);
        _learned.Remove(key);
    }

    /// <summary>Icons of programs that closed without removing them go; whether there were any.</summary>
    public bool DropClosed()
    {
        foreach (var key in _told.Where(t => !isWindow(t.Value)).Select(t => t.Key).ToList()) _told.Remove(key);
        var gone = _icons.Values.Where(i => !isWindow(i.Window)).Select(i => i.Key).ToList();
        foreach (var key in gone) Forget(key);
        return gone.Count > 0;
    }

    private static NotificationIcon Update(NotificationIcon icon, TrayService.NotifyData call)
    {
        if ((call.Flags & NIF_MESSAGE) != 0) icon = icon with { CallbackMessage = call.CallbackMessage };
        if ((call.Flags & NIF_ICON) != 0 && Picture(call.Icon) is var picture && !SamePixels(picture, icon.Image)) icon = icon with { Image = picture };
        if ((call.Flags & NIF_TIP) != 0) icon = icon with { Tip = call.Tip };
        if ((call.Flags & NIF_STATE) != 0 && (call.StateMask & NIS_HIDDEN) != 0) icon = icon with { Hidden = (call.State & NIS_HIDDEN) != 0 };
        return icon with { ShowTip = (call.Flags & NIF_SHOWTIP) != 0 || (icon.ShowTip && (call.Flags & NIF_TIP) == 0) };
    }

    /// <summary>
    /// The program's icon, copied now (it may destroy it once the call returns), frozen to be drawn
    /// on HUMA's UI thread. Tray icons are drawn small: 64 pixels is plenty at any scale.
    /// </summary>
    private static ImageSource? Picture(IntPtr icon) => IconImages.FromHandle(icon, 64);

    /// <summary>Whether two of these pictures show the same pixels (a program sent its icon again).</summary>
    private static bool SamePixels(ImageSource? a, ImageSource? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is not BitmapSource x || b is not BitmapSource y || x.PixelWidth != y.PixelWidth || x.PixelHeight != y.PixelHeight || x.Format != y.Format) return false;
        var stride = (x.PixelWidth * x.Format.BitsPerPixel + 7) / 8;
        var first = new byte[stride * x.PixelHeight];
        var second = new byte[first.Length];
        x.CopyPixels(first, stride, 0);
        y.CopyPixels(second, stride, 0);
        return first.AsSpan().SequenceEqual(second);
    }
}

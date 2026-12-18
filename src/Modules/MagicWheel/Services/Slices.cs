using MagicWheel.Models;

namespace MagicWheel.Services;

/// <summary>A slice as the menu shows it: made from a <see cref="WheelItem"/> when its ring opens.</summary>
internal sealed class Slice
{
    public required string Title { get; init; }

    /// <summary>A glyph of the icon font; null: the icon of <see cref="IconOf"/>'s item.</summary>
    public string? Glyph { get; init; }

    /// <summary>An action whose file, folder or program gives the slice its icon.</summary>
    public HumaAction? IconOf { get; init; }

    /// <summary>Its own slices (a submenu, the recent actions…), made when its ring opens; null: it runs.</summary>
    public Func<IReadOnlyList<Slice>>? Children { get; init; }

    /// <summary>What choosing it does.</summary>
    public Action? Run { get; init; }

    /// <summary>The action it runs, noted for Recent and Frequent.</summary>
    public HumaAction? Used { get; init; }

    public bool HasChildren => Children is not null;

    /// <summary>The icon once looked up (a shell icon is read once per opening).</summary>
    public System.Windows.Media.ImageSource? Icon { get; set; }
    public bool IconRead { get; set; }
}

/// <summary>Makes the slices of a menu: the user's items, and what the built-in ones hold now.</summary>
internal sealed class SliceMaker(WheelSettings settings, Func<ClipboardRing?> clipboard)
{
    private const int ListCount = 8;

    public IReadOnlyList<Slice> Make(IEnumerable<WheelItem> items) => items.Select(Make).ToList();

    public Slice Make(WheelItem item)
    {
        switch (item.Kind)
        {
            case WheelItemKind.Menu:
                var children = item.Items ?? new();
                return new Slice { Title = item.Title ?? Loc.Get("WheelMenu"), Glyph = "", Children = () => Make(children) };
            case WheelItemKind.Recent:
                return new Slice { Title = item.Title ?? Loc.Get("WheelRecent"), Glyph = "", Children = () => Actions(settings.Recent(ListCount)) };
            case WheelItemKind.Frequent:
                return new Slice { Title = item.Title ?? Loc.Get("WheelFrequent"), Glyph = "", Children = () => Actions(settings.Frequent(ListCount)) };
            case WheelItemKind.Clipboard:
                return new Slice { Title = item.Title ?? Loc.Get("WheelClipboard"), Glyph = "", Children = Clipboard };
            case WheelItemKind.Window:
                return new Slice
                {
                    Title = item.Title ?? Loc.Get("WheelWindow"), Glyph = "",
                    Children = () => WindowActions.All.Select(a => ActionSlice(new HumaAction { Kind = HumaActionKind.Command, Target = a.Id }, Loc.Get(a.ShortKey), note: false)).ToList(),
                };
            case WheelItemKind.Desktops:
                return new Slice { Title = item.Title ?? Loc.Get("WheelDesktops"), Glyph = "", Children = Desktops };
            default:
                return item.Action is { } action
                    ? ActionSlice(action, item.Title, note: true)
                    : new Slice { Title = item.Title ?? "?", Glyph = "" };
        }
    }

    private IReadOnlyList<Slice> Actions(IEnumerable<HumaAction> actions)
    {
        var list = actions.Select(a => ActionSlice(a, null, note: true)).ToList();
        return list.Count > 0 ? list : new[] { Empty() };
    }

    private IReadOnlyList<Slice> Clipboard()
    {
        if (clipboard() is not { } ring) return new[] { new Slice { Title = Loc.Get("WheelClipboardOff"), Glyph = "" } };
        var list = ring.Texts.Select(text => new Slice
        {
            Title = ClipboardRing.Title(text), Glyph = "",
            Run = () =>
            {
                if (ClipboardRing.Put(text)) HumaActions.Run(new HumaAction { Kind = HumaActionKind.Keys, Target = "Ctrl+V" });
            },
        }).ToList();
        return list.Count > 0 ? list : new[] { Empty() };
    }

    /// <summary>Each other desktop, and a new one: choosing takes the window the menu opened over there.</summary>
    private static IReadOnlyList<Slice> Desktops()
    {
        var desktops = VirtualDesktops.List();
        var target = WindowActions.Target;
        var here = target != IntPtr.Zero ? VirtualDesktopControl.DesktopOf(target) : null;
        here ??= VirtualDesktops.Current();
        var list = new List<Slice>();
        for (var i = 0; i < desktops.Count; i++)
        {
            if (desktops[i].Id == here) continue;
            var index = i;
            list.Add(new Slice { Title = desktops[i].Name, Glyph = "", Run = () => _ = VirtualDesktopControl.MoveWindow(WindowActions.Target, index) });
        }
        var count = Math.Max(1, desktops.Count);
        list.Add(new Slice { Title = Loc.Get("WheelDesktopNew"), Glyph = "", Run = () => _ = VirtualDesktopControl.MoveWindow(WindowActions.Target, count) });
        return list;
    }

    private static Slice Empty() => new() { Title = Loc.Get("WheelNothing"), Glyph = "" };

    public static Slice ActionSlice(HumaAction action, string? title, bool note) => new()
    {
        Title = title ?? HumaActions.Describe(action),
        Glyph = GlyphOf(action),
        IconOf = action.Kind is HumaActionKind.Open or HumaActionKind.Run ? action : null,
        Run = () => HumaActions.Run(action),
        Used = note ? action : null,
    };

    /// <summary>A glyph for actions without a file to take an icon from (keys, commands).</summary>
    public static string? GlyphOf(HumaAction action) => action.Kind switch
    {
        HumaActionKind.Keys => KeyGlyph(action.Target),
        HumaActionKind.Command => WindowActions.GlyphOf(action.Target) ?? "",
        _ when action.Target.Contains("://") => "", // a web address: a globe
        _ => null,
    };

    private static string KeyGlyph(string keys) => keys.Replace(" ", "").ToUpperInvariant() switch
    {
        "CTRL+C" => "",
        "CTRL+V" => "",
        "CTRL+X" => "",
        "CTRL+Z" => "",
        "CTRL+Y" => "",
        "CTRL+A" => "",
        "CTRL+S" => "",
        "CTRL+F" => "",
        "CTRL+P" => "",
        "CTRL+W" or "ALT+F4" => "",
        _ => "",
    };
}

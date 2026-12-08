using System.Runtime.InteropServices;
using Jardines.Native;
using static Huma.Core.Native.NativeMethods;
using static Jardines.Native.ShellViewConstants;

namespace Jardines.Services;

/// <summary>One real desktop icon. <see cref="Position"/> is in desktop-view coordinates.</summary>
public sealed record DesktopIcon(string Name, IntPtr Pidl, POINT Position);

/// <summary>All desktop icons at one moment. Owns the item IDs; dispose when replaced.</summary>
public sealed class IconSnapshot : IDisposable
{
    public IconSnapshot(List<DesktopIcon> icons, POINT spacing, POINT origin, IntPtr listView)
    {
        ListView = listView;
        Icons = icons;
        Spacing = spacing;
        Origin = origin;
        ByName = new Dictionary<string, DesktopIcon>(StringComparer.OrdinalIgnoreCase);
        foreach (var i in icons) ByName.TryAdd(i.Name, i);
    }

    public IReadOnlyList<DesktopIcon> Icons { get; }
    public Dictionary<string, DesktopIcon> ByName { get; }
    /// <summary>Size of one icon cell (icon + label + gaps), in pixels.</summary>
    public POINT Spacing { get; }
    /// <summary>Screen position (physical px) of the desktop view's (0,0).</summary>
    public POINT Origin { get; }
    /// <summary>Explorer's desktop icon list window the snapshot was read from.</summary>
    public IntPtr ListView { get; }

    public void Dispose()
    {
        foreach (var i in Icons) Marshal.FreeCoTaskMem(i.Pidl);
    }
}

/// <summary>
/// Reads and moves the real desktop icons through Explorer's desktop folder view (IFolderView).
/// Nothing is hidden or moved on disk; if Jardines stops, the icons simply stay where they are.
/// </summary>
public sealed class DesktopIcons
{
    private IFolderView2? _view;
    private bool _loggedFailure;

    private IFolderView2? View => _view ??= Acquire();

    public void Reset()
    {
        if (_view is not null)
        {
            try { Marshal.ReleaseComObject(_view); } catch { /* already gone */ }
        }
        _view = null;
    }

    public IconSnapshot? Snapshot()
    {
        var view = View;
        if (view is null) return null;

        if (view.ItemCount(SVGIO_ALLVIEW, out var count) != 0 || view.GetSpacing(out var spacing) != 0)
        {
            Reset(); // Explorer restarted; reconnect next time
            return null;
        }

        var icons = new List<DesktopIcon>(count);
        for (var i = 0; i < count; i++)
        {
            if (view.Item(i, out var pidl) != 0 || pidl == IntPtr.Zero) continue;
            if (view.GetItemPosition(pidl, out var pos) != 0 || NameOf(pidl) is not { } name)
            {
                Marshal.FreeCoTaskMem(pidl);
                continue;
            }
            icons.Add(new DesktopIcon(name, pidl, pos));
        }

        var origin = new POINT(0, 0);
        var lv = DesktopShell.FindListView();
        if (lv != IntPtr.Zero) ClientToScreen(lv, ref origin);
        return new IconSnapshot(icons, spacing, origin, lv);
    }

    public void Position(IReadOnlyList<(IntPtr Pidl, POINT At)> moves)
    {
        if (moves.Count == 0 || View is not { } view) return;
        var hr = view.SelectAndPositionItems((uint)moves.Count,
            moves.Select(m => m.Pidl).ToArray(), moves.Select(m => m.At).ToArray(), SVSI_POSITIONITEM);
        if (hr != 0) Log.Error($"Positioning desktop icons failed: 0x{hr:X8}");
    }

    /// <summary>Selects one desktop icon (and only that one), like clicking it.</summary>
    public void Select(string name)
    {
        using var snap = Snapshot();
        if (snap?.ByName.GetValueOrDefault(name) is not { } icon || View is not { } view) return;
        const uint SVSI_SELECT = 0x1, SVSI_DESELECTOTHERS = 0x4, SVSI_ENSUREVISIBLE = 0x8, SVSI_FOCUSED = 0x10;
        view.SelectAndPositionItems(1, new[] { icon.Pidl }, new[] { icon.Position },
            SVSI_SELECT | SVSI_DESELECTOTHERS | SVSI_ENSUREVISIBLE | SVSI_FOCUSED);
    }

    /// <summary>The desktop icons selected in Explorer right now (their names, as in snapshots), the focused one first.</summary>
    public List<string> SelectedNames()
    {
        var names = new List<string>();
        if (View is not { } view) return names;
        var indexes = new List<int>();
        for (var start = 0; view.GetSelectedItem(start, out var index) == 0 && index >= 0; start = index + 1)
            indexes.Add(index);
        if (view.GetFocusedItem(out var focused) == 0 && indexes.Remove(focused)) indexes.Insert(0, focused);
        foreach (var i in indexes)
        {
            if (view.Item(i, out var pidl) != 0 || pidl == IntPtr.Zero) continue;
            try { if (NameOf(pidl) is { } name) names.Add(name); }
            finally { Marshal.FreeCoTaskMem(pidl); }
        }
        return names;
    }

    /// <summary>Explorer's "Auto arrange icons" / "Align icons to grid", or null if unknown.</summary>
    public (bool AutoArrange, bool SnapToGrid)? GetArrangeFlags()
    {
        if (View is not { } view || view.GetCurrentFolderFlags(out var flags) != 0) return null;
        return ((flags & FWF_AUTOARRANGE) != 0, (flags & FWF_SNAPTOGRID) != 0);
    }

    /// <summary>Explorer's desktop icon size in pixels (View → Small/Medium/Large icons), or null if unknown.</summary>
    public int? GetIconSize() =>
        View is { } view && view.GetViewModeAndIconSize(out _, out var size) == 0 ? size : null;

    /// <summary>Same as desktop right-click → View → Small (32), Medium (48) or Large (96) icons.</summary>
    public void SetIconSize(int size)
    {
        var hr = View?.SetViewModeAndIconSize(FVM_ICON, size) ?? -1;
        if (hr != 0) Log.Error($"Setting the desktop icon size failed: 0x{hr:X8}");
    }

    public void DisableArrangeFlags() =>
        View?.SetCurrentFolderFlags(FWF_AUTOARRANGE | FWF_SNAPTOGRID, 0);

    private static string? NameOf(IntPtr pidl)
    {
        // A desktop child ID is also an absolute ID, since the desktop is the namespace root.
        if (SHGetNameFromIDList(pidl, SIGDN_DESKTOPABSOLUTEPARSING, out var p) != 0 || p == IntPtr.Zero) return null;
        try { return Marshal.PtrToStringUni(p); }
        finally { Marshal.FreeCoTaskMem(p); }
    }

    private IFolderView2? Acquire()
    {
        // Only the folder view is kept; the objects used to reach it are released at once (otherwise
        // each reconnect, e.g. after an Explorer restart, leaves three more COM wrappers behind).
        object? windows = null, disp = null, browser = null;
        try
        {
            windows = Activator.CreateInstance(Type.GetTypeFromCLSID(CLSID_ShellWindows)!)!;
            object loc = CSIDL_DESKTOP;
            object empty = null!;
            disp = ((IShellWindows)windows).FindWindowSW(ref loc, ref empty, SWC_DESKTOP, out _, SWFO_NEEDDISPATCH);

            var sid = SID_STopLevelBrowser;
            var iid = typeof(IShellBrowser).GUID;
            if (((IComServiceProvider)disp).QueryService(ref sid, ref iid, out browser) != 0) return null;
            if (((IShellBrowser)browser).QueryActiveShellView(out var shellView) != 0) return null;

            _loggedFailure = false;
            return (IFolderView2)shellView;
        }
        catch (Exception ex)
        {
            if (!_loggedFailure) Log.Error("Could not connect to the desktop folder view", ex);
            _loggedFailure = true;
            return null;
        }
        finally
        {
            // The same object can come back through two interfaces (same wrapper): release it once.
            foreach (var o in new[] { browser, disp, windows }.Where(o => o is not null).Distinct(ReferenceEqualityComparer.Instance))
            {
                if (o is null || !Marshal.IsComObject(o) || ReferenceEquals(o, _view)) continue;
                try { Marshal.ReleaseComObject(o); }
                catch (Exception) { /* already gone */ }
            }
        }
    }
}

using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Jardines.Services;
using static Huma.Core.Native.NativeMethods;

namespace Jardines.Native;

[ComImport, Guid("000214E6-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellFolder
{
    [PreserveSig] int ParseDisplayName(IntPtr hwnd, IntPtr bindCtx, [MarshalAs(UnmanagedType.LPWStr)] string name,
                                       out uint eaten, out IntPtr pidl, ref uint attributes);
    [PreserveSig] int _EnumObjects();
    [PreserveSig] int _BindToObject();
    [PreserveSig] int _BindToStorage();
    [PreserveSig] int _CompareIDs();
    [PreserveSig] int _CreateViewObject();
    [PreserveSig] int _GetAttributesOf();
    [PreserveSig] int GetUIObjectOf(IntPtr hwnd, uint count, [MarshalAs(UnmanagedType.LPArray)] IntPtr[] pidls,
                                    ref Guid riid, IntPtr reserved, out IntPtr ppv);
}

[ComImport, Guid("000214e4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IContextMenu
{
    [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint index, uint idCmdFirst, uint idCmdLast, uint flags);
    [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX info);
    [PreserveSig] int GetCommandString(UIntPtr idCmd, uint type, IntPtr reserved, StringBuilder name, uint cch);
}

[ComImport, Guid("000214f4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IContextMenu2
{
    [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint index, uint idCmdFirst, uint idCmdLast, uint flags);
    [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX info);
    [PreserveSig] int GetCommandString(UIntPtr idCmd, uint type, IntPtr reserved, StringBuilder name, uint cch);
    [PreserveSig] int HandleMenuMsg(uint msg, IntPtr wParam, IntPtr lParam);
}

[ComImport, Guid("bcfce0a0-ec17-11d0-8d10-00a0c90f2719"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IContextMenu3
{
    [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint index, uint idCmdFirst, uint idCmdLast, uint flags);
    [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX info);
    [PreserveSig] int GetCommandString(UIntPtr idCmd, uint type, IntPtr reserved, StringBuilder name, uint cch);
    [PreserveSig] int HandleMenuMsg(uint msg, IntPtr wParam, IntPtr lParam);
    [PreserveSig] int HandleMenuMsg2(uint msg, IntPtr wParam, IntPtr lParam, out IntPtr result);
}

[StructLayout(LayoutKind.Sequential)]
internal struct CMINVOKECOMMANDINFOEX
{
    public int cbSize;
    public uint fMask;
    public IntPtr hwnd;
    public IntPtr lpVerb;
    public IntPtr lpParameters;
    public IntPtr lpDirectory;
    public int nShow;
    public uint dwHotKey;
    public IntPtr hIcon;
    public IntPtr lpTitle;
    public IntPtr lpVerbW;
    public IntPtr lpParametersW;
    public IntPtr lpDirectoryW;
    public IntPtr lpTitleW;
    public POINT ptInvoke;
}

/// <summary>
/// The real Windows context menu (Open with, Send to, shell extensions…) for desktop items that a
/// garden draws itself. While it's open, the owner window must pass menu messages to
/// <see cref="HandleMenuMessage"/> so submenus like "Open with" can fill themselves.
/// </summary>
internal sealed class ShellContextMenu
{
    private const uint CMF_NORMAL = 0x0, CMF_EXTENDEDVERBS = 0x100, CMF_CANRENAME = 0x10;
    private const uint CMIC_MASK_UNICODE = 0x4000, CMIC_MASK_PTINVOKE = 0x20000000;
    private const uint GCS_VERBW = 4;
    private const uint TPM_RETURNCMD = 0x100, TPM_RIGHTBUTTON = 0x2;
    private const uint MF_STRING = 0x0, MF_SEPARATOR = 0x800, MF_POPUP = 0x10, MF_CHECKED = 0x8;
    private const uint FirstShellId = 1, LastShellId = 0x6FFF;
    private const int WM_INITMENUPOPUP = 0x0117, WM_DRAWITEM = 0x002B, WM_MEASUREITEM = 0x002C, WM_MENUCHAR = 0x0120;

    private static readonly Guid IID_IContextMenu = new("000214e4-0000-0000-c000-000000000046");

    private IContextMenu2? _menu2;
    private IContextMenu3? _menu3;

    /// <summary>
    /// Extra items Jardines adds at the end of the menu (ids from 0x7000 up). With children it is a
    /// submenu (its own action isn't used); checked items show a check mark.
    /// </summary>
    public sealed record Extra(string Text, Action Run, IReadOnlyList<Extra>? Children = null, bool Checked = false);

    /// <summary>
    /// Shows the menu for desktop items (full paths on the desktop, or ::{CLSID} names) at a screen point.
    /// </summary>
    /// <param name="rename">Called instead of the shell's "Rename", which needs a folder view to work.</param>
    /// <returns>false if the items aren't desktop items the shell can show a menu for.</returns>
    /// <param name="extended">Show the extended menu (what Shift+right-click shows in Explorer).</param>
    public bool Show(IntPtr owner, IReadOnlyList<string> items, POINT at, Action<string> rename, IReadOnlyList<Extra> extras, bool extended)
    {
        if (SHGetDesktopFolder(out var desktop) != 0 || desktop is null) return false;
        var pidls = new List<IntPtr>();
        IntPtr hmenu = IntPtr.Zero, unknown = IntPtr.Zero;
        IContextMenu? menu = null;
        try
        {
            foreach (var item in items)
            {
                // Children of the desktop folder are named relative to it (the user's and the public
                // desktop are merged there), so one menu can cover several of them.
                var name = item.StartsWith("::", StringComparison.Ordinal) ? item : Path.GetFileName(item);
                uint attributes = 0;
                if (desktop.ParseDisplayName(owner, IntPtr.Zero, name, out _, out var pidl, ref attributes) != 0 || pidl == IntPtr.Zero)
                    return false;
                pidls.Add(pidl);
            }
            if (pidls.Count == 0) return false;

            var iid = IID_IContextMenu;
            if (desktop.GetUIObjectOf(owner, (uint)pidls.Count, pidls.ToArray(), ref iid, IntPtr.Zero, out unknown) != 0) return false;
            menu = (IContextMenu)Marshal.GetObjectForIUnknown(unknown);
            _menu2 = menu as IContextMenu2;
            _menu3 = menu as IContextMenu3;

            hmenu = CreatePopupMenu();
            var flags = CMF_NORMAL | CMF_CANRENAME | (extended ? CMF_EXTENDEDVERBS : 0);
            if (menu.QueryContextMenu(hmenu, 0, FirstShellId, LastShellId, flags) < 0) return false;

            var actions = new List<Action>();
            if (extras.Count > 0)
            {
                AppendMenu(hmenu, MF_SEPARATOR, UIntPtr.Zero, null);
                AppendExtras(hmenu, extras, actions);
            }

            // The menu closes properly on an outside click only if its owner is in the foreground.
            SetForegroundWindow(owner);
            var cmd = TrackPopupMenuEx(hmenu, TPM_RETURNCMD | TPM_RIGHTBUTTON, at.X, at.Y, owner, IntPtr.Zero);
            PostMessage(owner, 0, IntPtr.Zero, IntPtr.Zero); // WM_NULL: see TrackPopupMenu's remarks

            if (cmd >= 0x7000 && cmd < 0x7000 + actions.Count)
            {
                actions[(int)cmd - 0x7000]();
            }
            else if (cmd >= FirstShellId && cmd <= LastShellId)
            {
                var offset = cmd - FirstShellId;
                var verb = new StringBuilder(64);
                menu.GetCommandString((UIntPtr)offset, GCS_VERBW, IntPtr.Zero, verb, (uint)verb.Capacity);
                if (verb.ToString().Equals("rename", StringComparison.OrdinalIgnoreCase) && items.Count == 1)
                {
                    rename(items[0]);
                }
                else
                {
                    var info = new CMINVOKECOMMANDINFOEX
                    {
                        cbSize = Marshal.SizeOf<CMINVOKECOMMANDINFOEX>(),
                        fMask = CMIC_MASK_UNICODE | CMIC_MASK_PTINVOKE,
                        hwnd = owner,
                        lpVerb = (IntPtr)offset,
                        lpVerbW = (IntPtr)offset,
                        nShow = 1, // SW_SHOWNORMAL
                        ptInvoke = at,
                    };
                    var hr = menu.InvokeCommand(ref info);
                    if (hr < 0 && hr != unchecked((int)0x800704C7)) Log.Error($"Context menu command failed: 0x{hr:X8}"); // not "cancelled"
                }
            }
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Showing the shell context menu failed", ex);
            return false;
        }
        finally
        {
            _menu2 = null;
            _menu3 = null;
            if (hmenu != IntPtr.Zero) DestroyMenu(hmenu);
            if (unknown != IntPtr.Zero) Marshal.Release(unknown);
            // Release now rather than at the next garbage collection: the menu keeps every shell
            // extension it loaded (Open with, Send to, Directory Opus…) in memory until then.
            if (menu is not null) Marshal.ReleaseComObject(menu);
            foreach (var p in pidls) Marshal.FreeCoTaskMem(p);
            Marshal.ReleaseComObject(desktop);
        }
    }

    /// <summary>Owner window procedure hook: lets the menu draw and fill submenus. True if handled.</summary>
    public bool HandleMenuMessage(int msg, IntPtr wParam, IntPtr lParam, out IntPtr result)
    {
        result = IntPtr.Zero;
        if (msg is not (WM_INITMENUPOPUP or WM_DRAWITEM or WM_MEASUREITEM or WM_MENUCHAR)) return false;
        if (_menu3 is not null) return _menu3.HandleMenuMsg2((uint)msg, wParam, lParam, out result) == 0;
        if (_menu2 is not null) return _menu2.HandleMenuMsg((uint)msg, wParam, lParam) == 0;
        return false;
    }

    [DllImport("shell32.dll")] private static extern int SHGetDesktopFolder(out IShellFolder folder);
    /// <summary>Adds the extras (and their submenus); each command's id is 0x7000 + its index in <paramref name="actions"/>.</summary>
    private static void AppendExtras(IntPtr menu, IReadOnlyList<Extra> extras, List<Action> actions)
    {
        foreach (var extra in extras)
        {
            if (extra.Children is { Count: > 0 } children)
            {
                var sub = CreatePopupMenu(); // owned by the parent menu once appended: destroyed with it
                AppendExtras(sub, children, actions);
                AppendMenu(menu, MF_POPUP, (UIntPtr)(ulong)sub.ToInt64(), extra.Text);
                continue;
            }
            AppendMenu(menu, MF_STRING | (extra.Checked ? MF_CHECKED : 0), (UIntPtr)(uint)(0x7000 + actions.Count), extra.Text);
            actions.Add(extra.Run);
        }
    }

    [DllImport("user32.dll")] private static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll")] private static extern bool DestroyMenu(IntPtr hmenu);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool AppendMenu(IntPtr hmenu, uint flags, UIntPtr id, string? text);
    [DllImport("user32.dll")] private static extern uint TrackPopupMenuEx(IntPtr hmenu, uint flags, int x, int y, IntPtr hwnd, IntPtr tpm);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
}

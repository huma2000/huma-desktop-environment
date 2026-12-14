using System.Runtime.InteropServices;

namespace Huma.Core;

/// <summary>
/// Windows' virtual desktops through Explorer's internal interface (v0.35), for what Windows has no
/// public way to do: naming a desktop (as Task View shows it) and moving another program's window
/// to a desktop without switching there. Undocumented, and its layout changes between Windows
/// builds: HDE uses the Windows 11 24H2 layout (also answered by later builds) only after checking
/// it, read only, against what Explorer records in the registry (how many desktops, their IDs and
/// the one in use). When the check fails, or Explorer isn't running, <see cref="Available"/> is
/// false and HDE does it the public way (<see cref="VirtualDesktopControl"/>).
/// </summary>
public static unsafe class ExplorerDesktops
{
    private static readonly Guid ImmersiveShell = new("C2F03A33-21F5-47FA-B4BB-156362A2F239");
    private static readonly Guid ManagerService = new("C5E0CDCA-7B6E-41B2-9FC4-D93975CC467B");
    private static readonly Guid ManagerIid = new("53F5CA0B-158F-4124-900C-057158060B27");   // 24H2
    private static readonly Guid DesktopIid = new("3F07F4BE-B107-441A-AF0F-39D82529072C");
    private static readonly Guid ViewsIid = new("1841C6D7-4F9D-42C0-AF41-8747538F10E5");

    // IVirtualDesktopManagerInternal (24H2): the table's places of the methods used.
    private const int GetCount = 3, MoveViewToDesktop = 4, GetCurrentDesktop = 6, GetDesktops = 7, FindDesktop = 14, SetDesktopName = 16;
    // IVirtualDesktop: GetId; IApplicationViewCollection: GetViewForHwnd; IObjectArray: GetCount, GetAt.
    private const int DesktopGetId = 4, GetViewForHwnd = 6, ArrayCount = 3, ArrayAt = 4;

    private static bool? _checked;
    private static IntPtr _checkedFor; // Explorer's tray window when checked: a new Explorer is checked again

    /// <summary>The interface answers, in the layout HDE knows (checked once per Explorer).</summary>
    public static bool Available
    {
        get
        {
            var tray = FindWindow("Shell_TrayWnd", null);
            if (tray == IntPtr.Zero) return false;
            if (_checked is { } known && _checkedFor == tray) return known;
            _checkedFor = tray;
            _checked = Check();
            if (_checked == false) Log.Error("Windows' internal virtual desktop interface isn't the one HDE knows; desktops are named and moved the public way");
            return _checked.Value;
        }
    }

    /// <summary>The read-only check: its count, its desktops' IDs in order and the one in use match Explorer's registry.</summary>
    private static bool Check()
    {
        try
        {
            using var shell = Shell();
            if (shell is null) return false;
            var manager = shell.Manager;
            int count;
            if (Call(manager, GetCount, &count) != 0) return false;
            var registry = VirtualDesktops.List().Select(d => d.Id).ToList();
            if (registry.Count == 0) return count == 1; // one desktop: Explorer records none
            if (count != registry.Count) return false;
            var ids = Ids(manager);
            if (!ids.SequenceEqual(registry)) return false;
            IntPtr current;
            if (Call(manager, GetCurrentDesktop, &current) != 0) return false;
            try { return IdOf(current) == VirtualDesktops.Current(); }
            finally { Marshal.Release(current); }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or AccessViolationException)
        {
            Log.Error("Checking Windows' internal virtual desktop interface failed", ex);
            return false;
        }
    }

    /// <summary>Names a desktop, as renaming it in Task View does (empty: back to "Desktop N"). False if it couldn't.</summary>
    public static bool Rename(Guid desktop, string name)
    {
        if (!Available) return false;
        try
        {
            using var shell = Shell();
            if (shell is null || Find(shell.Manager, desktop) is not { } found) return false;
            try
            {
                if (WindowsCreateString(name, (uint)name.Length, out var text) != 0) return false;
                try
                {
                    return ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, int>)Slot(shell.Manager, SetDesktopName))(shell.Manager, found, text) == 0;
                }
                finally
                {
                    WindowsDeleteString(text);
                }
            }
            finally
            {
                Marshal.Release(found);
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            Log.Error("Renaming a virtual desktop failed", ex);
            return false;
        }
    }

    /// <summary>Moves a window (any program's) to a desktop without switching there. False if it couldn't.</summary>
    public static bool Move(IntPtr hwnd, Guid desktop)
    {
        if (!Available) return false;
        try
        {
            using var shell = Shell();
            if (shell is null) return false;
            IntPtr view;
            if (((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)Slot(shell.Views, GetViewForHwnd))(shell.Views, hwnd, &view) != 0 || view == IntPtr.Zero) return false;
            try
            {
                if (Find(shell.Manager, desktop) is not { } found) return false;
                try
                {
                    return ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, int>)Slot(shell.Manager, MoveViewToDesktop))(shell.Manager, view, found) == 0;
                }
                finally
                {
                    Marshal.Release(found);
                }
            }
            finally
            {
                Marshal.Release(view);
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            Log.Error("Moving a window to a virtual desktop failed", ex);
            return false;
        }
    }

    private static IntPtr? Find(IntPtr manager, Guid id)
    {
        IntPtr found;
        return Call(manager, FindDesktop, &id, &found) == 0 && found != IntPtr.Zero ? found : null;
    }

    private static List<Guid> Ids(IntPtr manager)
    {
        var ids = new List<Guid>();
        IntPtr array;
        if (Call(manager, GetDesktops, &array) != 0 || array == IntPtr.Zero) return ids;
        try
        {
            uint count;
            ((delegate* unmanaged[Stdcall]<IntPtr, uint*, int>)Slot(array, ArrayCount))(array, &count);
            for (uint i = 0; i < count; i++)
            {
                var iid = DesktopIid;
                IntPtr desktop;
                if (((delegate* unmanaged[Stdcall]<IntPtr, uint, Guid*, IntPtr*, int>)Slot(array, ArrayAt))(array, i, &iid, &desktop) != 0) continue;
                ids.Add(IdOf(desktop));
                Marshal.Release(desktop);
            }
        }
        finally
        {
            Marshal.Release(array);
        }
        return ids;
    }

    private static Guid IdOf(IntPtr desktop)
    {
        Guid id;
        return ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, int>)Slot(desktop, DesktopGetId))(desktop, &id) == 0 ? id : Guid.Empty;
    }

    private static void* Slot(IntPtr obj, int index) => (*(void***)obj)[index];
    private static int Call(IntPtr obj, int index, void* a) => ((delegate* unmanaged[Stdcall]<IntPtr, void*, int>)Slot(obj, index))(obj, a);
    private static int Call(IntPtr obj, int index, void* a, void* b) => ((delegate* unmanaged[Stdcall]<IntPtr, void*, void*, int>)Slot(obj, index))(obj, a, b);

    /// <summary>The desktop manager and the window views, got from Explorer's immersive shell; released together.</summary>
    private sealed class Objects : IDisposable
    {
        public IntPtr Manager, Views;

        public void Dispose()
        {
            if (Manager != IntPtr.Zero) Marshal.Release(Manager);
            if (Views != IntPtr.Zero) Marshal.Release(Views);
        }
    }

    private static Objects? Shell()
    {
        if (Type.GetTypeFromCLSID(ImmersiveShell) is not { } type || Activator.CreateInstance(type) is not IServiceProvider provider) return null;
        try
        {
            var objects = new Objects();
            var service = ManagerService;
            var iid = ManagerIid;
            if (provider.QueryService(ref service, ref iid, out objects.Manager) != 0) return null;
            var views = ViewsIid;
            if (provider.QueryService(ref views, ref views, out objects.Views) != 0)
            {
                objects.Dispose();
                return null;
            }
            return objects;
        }
        finally
        {
            Marshal.ReleaseComObject(provider);
        }
    }

    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IServiceProvider
    {
        [PreserveSig] int QueryService(ref Guid service, ref Guid iid, out IntPtr found);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string cls, string? name);
    [DllImport("combase.dll", CharSet = CharSet.Unicode)] private static extern int WindowsCreateString(string text, uint length, out IntPtr hstring);
    [DllImport("combase.dll")] private static extern int WindowsDeleteString(IntPtr hstring);
}

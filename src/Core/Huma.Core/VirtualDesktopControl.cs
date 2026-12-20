using System.Runtime.InteropServices;

namespace Huma.Core;

/// <summary>
/// Switching virtual desktops, making and closing them, and moving windows between them. Windows
/// has no public way to switch desktops or to move another program's window, so:
/// <list type="bullet">
/// <item>switching presses Windows' own keys (Ctrl+Win+Left/Right), one step at a time, waiting
/// for each to take (Explorer writes the desktop in use to the registry);</item>
/// <item>a window is moved with Windows' public call when Windows allows it (HUMA's own), and
/// otherwise taken along: hidden, the desktop switched, and shown again (a window shown goes to the
/// desktop in view). Windows' public call then says where it is.</item>
/// </list>
/// With HDE as the shell and no Explorer, all of it goes to HDE's own desktops (<see cref="Native.HdeDesktops"/>).
/// Beside Explorer, naming desktops and moving windows without switching use Explorer's internal
/// interface when it's the one HDE knows (<see cref="ExplorerDesktops"/>).
/// </summary>
public static class VirtualDesktopControl
{
    private static readonly TimeSpan StepWait = TimeSpan.FromMilliseconds(700);
    private static bool _busy;

    /// <summary>The desktop in use, as an index in <see cref="VirtualDesktops.List"/>; -1 if Windows doesn't say.</summary>
    public static int CurrentIndex(IReadOnlyList<VirtualDesktops.Desktop> desktops) =>
        VirtualDesktops.Current() is { } current ? desktops.ToList().FindIndex(d => d.Id == current) : -1;

    /// <summary>Switches to the desktop at <paramref name="index"/>. False if it didn't (or another switch is going on).</summary>
    public static async Task<bool> SwitchTo(int index)
    {
        if (OwnDesktops.Running)
        {
            OwnDesktops.SwitchTo(index);
            return OwnDesktops.Current == index;
        }
        if (_busy) return false;
        _busy = true;
        try
        {
            return await Step(index);
        }
        finally
        {
            _busy = false;
        }
    }

    private static async Task<bool> Step(int index)
    {
        var desktops = VirtualDesktops.List();
        if (index < 0 || index >= desktops.Count) return false;
        for (var guard = 0; guard < desktops.Count; guard++)
        {
            var now = CurrentIndex(desktops);
            if (now < 0) return false;
            if (now == index) return true;
            HumaActions.Run(new HumaAction { Kind = HumaActionKind.Keys, Target = now < index ? "Ctrl+Win+Right" : "Ctrl+Win+Left" });
            if (!await Changed(desktops[now].Id)) return false;
        }
        return CurrentIndex(desktops) == index;
    }

    /// <summary>Waits until the desktop in use isn't <paramref name="from"/> any more (null: with one desktop Windows records none).</summary>
    private static async Task<bool> Changed(Guid? from)
    {
        var until = DateTime.UtcNow + StepWait;
        while (DateTime.UtcNow < until)
        {
            await Task.Delay(25);
            if (VirtualDesktops.Current() is { } now && now != from) return true;
        }
        return false;
    }

    /// <summary>The next or the previous desktop (<paramref name="by"/> 1 or -1).</summary>
    public static Task<bool> Switch(int by)
    {
        var desktops = VirtualDesktops.List();
        var now = CurrentIndex(desktops);
        return now < 0 ? Task.FromResult(false) : SwitchTo(Math.Clamp(now + by, 0, desktops.Count - 1));
    }

    /// <summary>A new desktop, at the end; Windows switches to it.</summary>
    public static void New()
    {
        if (OwnDesktops.Running) OwnDesktops.Add();
        else HumaActions.Run(new HumaAction { Kind = HumaActionKind.Keys, Target = "Ctrl+Win+D" });
    }

    /// <summary>Closes the desktop in use; its windows go to the one beside it.</summary>
    public static void CloseCurrent()
    {
        if (OwnDesktops.Running) OwnDesktops.CloseCurrent();
        else HumaActions.Run(new HumaAction { Kind = HumaActionKind.Keys, Target = "Ctrl+Win+F4" });
    }

    /// <summary>Task View: every desktop and its windows.</summary>
    public static void TaskView()
    {
        if (OwnDesktops.Running) Native.TaskSwitcher.Overview(); // Task View is Explorer's
        else HumaActions.Run(new HumaAction { Kind = HumaActionKind.Keys, Target = "Win+Tab" });
    }

    /// <summary>Desktops can be named: HDE's own, or Windows' through Explorer's internal interface.</summary>
    public static bool CanRename => OwnDesktops.Running || ExplorerDesktops.Available;

    /// <summary>Names the desktop at <paramref name="index"/> ("": "Desktop N" again). False if it couldn't.</summary>
    public static bool Rename(int index, string name)
    {
        name = name.Trim();
        if (name == Loc.Format("HumaVirtualDesktopNumber", index + 1)) name = ""; // its usual name, typed back
        if (OwnDesktops.Running)
        {
            OwnDesktops.Rename(index, name);
            return true;
        }
        var desktops = VirtualDesktops.List();
        return index >= 0 && index < desktops.Count && ExplorerDesktops.Rename(desktops[index].Id, name);
    }

    /// <summary>
    /// Sends a window to the desktop at <paramref name="index"/> without switching there, when that
    /// can be done (HDE's desktops, or Explorer's internal interface); otherwise the public way,
    /// which takes it there and switches with it.
    /// </summary>
    public static async Task<bool> Send(IntPtr hwnd, int index)
    {
        if (OwnDesktops.Running) return OwnDesktops.SendTo(hwnd, index);
        var desktops = VirtualDesktops.List();
        if (index < 0 || index >= desktops.Count) return false;
        if (DesktopOf(hwnd) == desktops[index].Id) return true;
        if (ExplorerDesktops.Move(hwnd, desktops[index].Id)) return true;
        return await MoveWindow(hwnd, index);
    }

    /// <summary>The desktop a window is on; null if Windows doesn't say (a window on every desktop, say).</summary>
    public static Guid? DesktopOf(IntPtr hwnd)
    {
        if (OwnDesktops.Running) return OwnDesktops.DesktopOf(hwnd) is { } index ? OwnDesktops.IdOf(index) : null;
        try
        {
            return Manager()?.GetWindowDesktopId(hwnd, out var id) == 0 && id != Guid.Empty ? id : null;
        }
        catch (COMException)
        {
            return null;
        }
    }

    /// <summary>
    /// Moves <paramref name="hwnd"/> to the desktop at <paramref name="index"/>, switching there with
    /// it (the window comes along in front). <paramref name="index"/> past the last: a new desktop.
    /// </summary>
    public static async Task<bool> MoveWindow(IntPtr hwnd, int index)
    {
        if (OwnDesktops.Running) return OwnDesktops.MoveWindow(hwnd, index);
        if (_busy || hwnd == IntPtr.Zero || !IsWindow(hwnd)) return false;
        _busy = true;
        var hidden = false;
        try
        {
            var desktops = VirtualDesktops.List();
            var fresh = index >= desktops.Count;
            if (index < 0) return false;
            if (!fresh && DesktopOf(hwnd) == desktops[index].Id) return true; // already there

            // Explorer's internal interface: any window, no hiding.
            if (!fresh && ExplorerDesktops.Move(hwnd, desktops[index].Id))
            {
                await Step(index);
                Forward(hwnd);
                return true;
            }

            // Windows' own call: only for HUMA's windows, but exact.
            if (!fresh && Manager() is { } manager)
            {
                var target = desktops[index].Id;
                try
                {
                    if (manager.MoveWindowToDesktop(hwnd, ref target) == 0)
                    {
                        await Step(index);
                        Forward(hwnd);
                        return true;
                    }
                }
                catch (COMException)
                {
                    // Another program's window: taken along instead.
                }
            }

            if (!IsWindowVisible(hwnd)) return false;
            ShowWindow(hwnd, 0 /* SW_HIDE */);
            if (IsWindowVisible(hwnd)) return false; // run as administrator: Windows doesn't let HUMA hide it
            hidden = true;
            var before = VirtualDesktops.Current();
            if (fresh)
            {
                New();
                if (!await Changed(before)) return false;
            }
            else if (!await Step(index)) return false;
            ShowWindow(hwnd, 5 /* SW_SHOW */);
            hidden = false;
            Forward(hwnd);
            var now = VirtualDesktops.Current();
            var landed = DesktopOf(hwnd);
            if (landed is not null && now is not null && landed != now) Log.Error("A window taken to another virtual desktop stayed where it was");
            return landed is null || landed == now;
        }
        catch (Exception ex)
        {
            Log.Error("Moving a window to another virtual desktop failed", ex);
            return false;
        }
        finally
        {
            if (hidden && IsWindow(hwnd)) ShowWindow(hwnd, 5); // never left hidden
            _busy = false;
        }
    }

    /// <summary>
    /// The moved window in front. Windows only lets the program that had the last input do that, and
    /// the menu's click never reached HUMA: an empty mouse input of its own counts.
    /// </summary>
    private static void Forward(IntPtr hwnd)
    {
        var input = new Native.NativeMethods.INPUT[1];
        Native.NativeMethods.SendInput(1, input, Marshal.SizeOf<Native.NativeMethods.INPUT>());
        SetForegroundWindow(hwnd);
    }

    private static IVirtualDesktopManager? Manager()
    {
        try
        {
            return (IVirtualDesktopManager?)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("aa509086-5ca9-4c25-8f95-589d3c07b48a"))!);
        }
        catch (Exception)
        {
            return null; // Windows without virtual desktops' public interface
        }
    }

    /// <summary>Windows' public interface for virtual desktops (it reads where windows are; moves only the caller's own).</summary>
    [ComImport, Guid("a5cd92ff-29be-454c-8d04-d82879fb3f1b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IVirtualDesktopManager
    {
        [PreserveSig] int IsWindowOnCurrentVirtualDesktop(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] out bool onCurrent);
        [PreserveSig] int GetWindowDesktopId(IntPtr hwnd, out Guid desktop);
        [PreserveSig] int MoveWindowToDesktop(IntPtr hwnd, ref Guid desktop);
    }

    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int command);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
}

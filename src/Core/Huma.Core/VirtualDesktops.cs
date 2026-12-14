using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace Huma.Core;

/// <summary>
/// Windows' virtual desktops (Task View), as Explorer records them in the registry: which ones
/// there are, their names and the one in use. Read only; Jardines never switches desktops.
/// With HDE as the shell and no Explorer, HDE's own desktops answer instead (<see cref="Native.HdeDesktops"/>).
/// </summary>
public static class VirtualDesktops
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops";

    public sealed record Desktop(Guid Id, string Name);

    /// <summary>The virtual desktops, in Task View's order, named as there ("Desktop 2" when not renamed).</summary>
    public static List<Desktop> List()
    {
        var list = new List<Desktop>();
        if (Native.HdeDesktops.Running)
        {
            for (var i = 0; i < Native.HdeDesktops.Count; i++) list.Add(new Desktop(Native.HdeDesktops.IdOf(i), Loc.Format("HumaVirtualDesktopNumber", i + 1)));
            return list;
        }
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            var ids = Guids(key?.GetValue("VirtualDesktopIDs") as byte[]);
            for (var i = 0; i < ids.Count; i++)
            {
                using var desktop = key?.OpenSubKey($@"Desktops\{ids[i]:B}");
                var name = desktop?.GetValue("Name") as string;
                list.Add(new Desktop(ids[i], string.IsNullOrWhiteSpace(name) ? Loc.Format("HumaVirtualDesktopNumber", i + 1) : name));
            }
        }
        catch (Exception ex)
        {
            Log.Error("Reading the virtual desktops failed", ex);
        }
        return list;
    }

    /// <summary>The virtual desktop in use; null if Windows doesn't say (one desktop only, or an older Windows).</summary>
    public static Guid? Current()
    {
        if (Native.HdeDesktops.Running) return Native.HdeDesktops.IdOf(Native.HdeDesktops.Current);
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            if (key?.GetValue("CurrentVirtualDesktop") is byte[] { Length: 16 } bytes) return new Guid(bytes);
            // Windows 10 keeps it per sign-in session.
            using var session = Registry.CurrentUser.OpenSubKey(
                $@"Software\Microsoft\Windows\CurrentVersion\Explorer\SessionInfo\{System.Diagnostics.Process.GetCurrentProcess().SessionId}\VirtualDesktops");
            return session?.GetValue("CurrentVirtualDesktop") is byte[] { Length: 16 } old ? new Guid(old) : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>The IDs packed one after another, 16 bytes each.</summary>
    internal static List<Guid> Guids(byte[]? packed)
    {
        var ids = new List<Guid>();
        if (packed is null) return ids;
        for (var i = 0; i + 16 <= packed.Length; i += 16) ids.Add(new Guid(packed.AsSpan(i, 16)));
        return ids;
    }

    /// <summary>
    /// Whether a garden limited to <paramref name="only"/> shows on <paramref name="current"/>. Shown
    /// when unlimited, when Windows doesn't say which desktop is in use, and when none of its desktops
    /// exist any more (a removed desktop never loses a garden).
    /// </summary>
    public static bool Shows(IReadOnlyCollection<Guid>? only, Guid? current, IReadOnlyCollection<Guid> existing)
    {
        if (only is not { Count: > 0 } || current is not { } now) return true;
        if (only.Contains(now)) return true;
        return !only.Any(existing.Contains);
    }

    /// <summary>
    /// Calls <paramref name="changed"/> (on a worker thread) whenever Explorer writes to its virtual
    /// desktop settings: switching desktops, adding, removing or renaming one. No polling: Windows
    /// signals the change (<c>RegNotifyChangeKeyValue</c>).
    /// </summary>
    public sealed class Watcher : IDisposable
    {
        private readonly ManualResetEvent _stop = new(false);
        private readonly Thread _thread;
        private readonly Action _hde;

        public Watcher(Action changed)
        {
            _hde = changed;
            Native.HdeDesktops.Changed += _hde; // HDE's own desktops, as the shell
            _thread = new Thread(() => Run(changed)) { IsBackground = true, Name = "HUMA virtual desktops" };
            _thread.Start();
        }

        private void Run(Action changed)
        {
            var failures = 0;
            while (!_stop.WaitOne(0))
            {
                try
                {
                    // Only the virtual desktops' own key (Explorer writes elsewhere under its key all the
                    // time). It appears once a second desktop is made: until then, look again now and then.
                    using var key = Registry.CurrentUser.OpenSubKey(Key)
                                    ?? Registry.CurrentUser.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\Explorer\SessionInfo\{System.Diagnostics.Process.GetCurrentProcess().SessionId}\VirtualDesktops");
                    if (key is null)
                    {
                        if (_stop.WaitOne(TimeSpan.FromMinutes(1))) return;
                        changed(); // maybe it's there now
                        continue;
                    }
                    using var signal = new AutoResetEvent(false);
                    var error = RegNotifyChangeKeyValue(key.Handle, true, REG_NOTIFY_CHANGE_NAME | REG_NOTIFY_CHANGE_LAST_SET,
                        signal.SafeWaitHandle, true);
                    if (error != 0) throw new System.ComponentModel.Win32Exception(error);
                    if (WaitHandle.WaitAny(new WaitHandle[] { _stop, signal }) == 0) return;
                    failures = 0;
                    changed();
                }
                catch (Exception ex)
                {
                    if (failures++ < 3) Log.Error("Watching the virtual desktops failed", ex);
                    if (_stop.WaitOne(TimeSpan.FromSeconds(Math.Min(60, 5 * failures)))) return;
                }
            }
        }

        public void Dispose()
        {
            Native.HdeDesktops.Changed -= _hde;
            _stop.Set();
            _thread.Join(TimeSpan.FromSeconds(2));
            _stop.Dispose();
        }
    }

    private const int REG_NOTIFY_CHANGE_NAME = 0x1, REG_NOTIFY_CHANGE_LAST_SET = 0x4;

    [DllImport("advapi32.dll")]
    private static extern int RegNotifyChangeKeyValue(SafeRegistryHandle key, bool watchSubtree, int filter, SafeWaitHandle evt, bool asynchronous);
}

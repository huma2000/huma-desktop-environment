using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Shell.Services;

/// <summary>
/// A notification clicked (or one of its buttons) when HDE shows it: the program is told the way
/// Windows tells it, as far as another program can.
/// - <b>Protocol</b> notifications and buttons: their address is opened.
/// - <b>Desktop programs</b> with a notification activator (the COM class they register, named in
///   their Start menu shortcut or under <c>AppUserModelId</c> in the registry):
///   <c>INotificationActivationCallback::Activate</c> with the arguments and what was typed, as
///   Windows calls it.
/// - <b>Packaged apps</b>: started through Windows' activation manager with the arguments
///   (they get them as launch arguments; the notification's own activation is Windows' alone).
/// - <b>Anything else</b>: the program is started.
/// </summary>
public static class ToastActivation
{
    /// <summary>What a click does, decided from the notification alone (no system calls): for tests and for <see cref="Activate"/>.</summary>
    public enum Way { Nothing, Dismiss, Protocol, Activator, Package, Start }

    /// <summary>How a click with <paramref name="arguments"/> and <paramref name="activationType"/> reaches the program.</summary>
    public static Way WayFor(string appId, string arguments, string activationType, bool hasActivator)
    {
        if (activationType == "system") return arguments is "dismiss" ? Way.Dismiss : Way.Nothing; // snooze and dismiss belong to Windows
        // Any app can send notifications (sandboxed ones too): an address is opened only if it can't
        // start a program, as Windows' own notifications refuse files. Otherwise the app is opened.
        if (activationType == "protocol") return SafeAddress(arguments) ? Way.Protocol : Way.Start;
        if (hasActivator) return Way.Activator;
        if (IsPackaged(appId)) return Way.Package;
        return activationType == "background" ? Way.Nothing : Way.Start;
    }

    /// <summary>
    /// Addresses that start programs or reach other computers' files when opened: Windows' own, and
    /// Office's (<c>ms-word:ofe|u|https://…</c> opens a document from anywhere, as the attacks through
    /// ms-msdt began), Windows setup's, and directories' (which hand the computer's sign-in to whoever answers).
    /// </summary>
    private static readonly HashSet<string> RefusedSchemes = new(StringComparer.OrdinalIgnoreCase)
    {
        "file", "shell", "search", "search-ms", "ms-msdt", "ms-officecmd", "ms-appinstaller", "javascript", "vbscript", "res", "its", "mk", "ms-its", "hcp",
        "ms-word", "ms-excel", "ms-powerpoint", "ms-visio", "ms-access", "ms-project", "ms-publisher", "ms-spd", "ms-infopath", "ms-onenote",
        "ms-cxh", "ms-cxh-full", "ldap", "ldaps", "jnlp",
    };

    /// <summary>
    /// A notification's address that may be opened when clicked: a web address or an app's own
    /// protocol, never a file, a path, a network share or one of the addresses that run commands.
    /// </summary>
    public static bool SafeAddress(string address)
    {
        if (string.IsNullOrWhiteSpace(address) || address.StartsWith(@"\\", StringComparison.Ordinal) || address.StartsWith("//", StringComparison.Ordinal)) return false;
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.IsFile || uri.IsUnc) return false;
        // "C:\x" parses as a file address; a one-letter scheme is a drive anyway.
        return uri.Scheme.Length > 1 && !RefusedSchemes.Contains(uri.Scheme);
    }

    /// <summary>A packaged app's ID: its family name, "!", its app's name.</summary>
    public static bool IsPackaged(string appId) => appId.Contains('!');

    /// <summary>Tells the program; on a thread of its own (COM servers may take a moment to start).</summary>
    public static void Activate(WindowsToast toast, string arguments, string activationType, IReadOnlyDictionary<string, string> inputs)
    {
        var thread = new Thread(() =>
        {
            try
            {
                var activator = ActivatorOf(toast.AppId);
                switch (WayFor(toast.AppId, arguments, activationType, activator is not null))
                {
                    case Way.Protocol:
                        Launch.Open(arguments);
                        break;
                    case Way.Activator:
                        if (!CallActivator(activator!.Value, toast.AppId, arguments, inputs)) Launch.Open(WindowApps.AppsFolderPath(toast.AppId));
                        break;
                    case Way.Package:
                        if (!ActivatePackage(toast.AppId, arguments)) Launch.Open(WindowApps.AppsFolderPath(toast.AppId));
                        break;
                    case Way.Start:
                        Launch.Open(WindowApps.AppsFolderPath(toast.AppId));
                        break;
                }
            }
            catch (Exception ex)
            {
                Log.Error("Telling a program about its notification failed", ex);
            }
        }) { IsBackground = true, Name = "HUMA notification activation" };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
    }

    private static readonly Dictionary<string, Guid?> Activators = new(StringComparer.OrdinalIgnoreCase);
    private static Dictionary<string, Guid>? _fromShortcuts;

    /// <summary>The program's notification activator: from the registry, else from its Start menu shortcut; null if it has none.</summary>
    public static Guid? ActivatorOf(string appId)
    {
        lock (Activators)
        {
            if (Activators.TryGetValue(appId, out var known)) return known;
            Guid? found = null;
            foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
            {
                using var key = hive.OpenSubKey($@"Software\Classes\AppUserModelId\{appId}");
                if (key?.GetValue("CustomActivator") is string text && Guid.TryParse(text, out var clsid))
                {
                    found = clsid;
                    break;
                }
            }
            if (found is null && !IsPackaged(appId))
            {
                _fromShortcuts ??= ReadShortcuts();
                if (_fromShortcuts.TryGetValue(appId, out var clsid)) found = clsid;
            }
            Activators[appId] = found;
            return found;
        }
    }

    /// <summary>Every Start menu shortcut naming an app ID and a notification activator (System.AppUserModel.ID and .ToastActivatorCLSID).</summary>
    private static Dictionary<string, Guid> ReadShortcuts()
    {
        var found = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.Programs), Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms) })
        {
            if (!Directory.Exists(root)) continue;
            IEnumerable<string> links;
            try { links = Directory.EnumerateFiles(root, "*.lnk", SearchOption.AllDirectories).Take(2000).ToList(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            foreach (var link in links)
            {
                if (ShortcutActivator(link) is { } pair) found.TryAdd(pair.AppId, pair.Clsid);
            }
        }
        return found;
    }

    private static (string AppId, Guid Clsid)? ShortcutActivator(string link)
    {
        var iid = typeof(IPropertyStore).GUID;
        if (SHGetPropertyStoreFromParsingName(link, IntPtr.Zero, 0 /* GPS_DEFAULT */, ref iid, out var store) != 0 || store is null) return null;
        try
        {
            var idKey = new PROPERTYKEY { fmtid = AppUserModel, pid = 5 };
            var clsidKey = new PROPERTYKEY { fmtid = AppUserModel, pid = 26 };
            if (store.GetValue(ref clsidKey, out var clsidValue) != 0) return null;
            try
            {
                if (clsidValue.vt != 72 /* VT_CLSID */ || clsidValue.p == IntPtr.Zero) return null;
                var clsid = Marshal.PtrToStructure<Guid>(clsidValue.p);
                if (store.GetValue(ref idKey, out var idValue) != 0) return null;
                try
                {
                    return idValue.vt == 31 /* VT_LPWSTR */ && Marshal.PtrToStringUni(idValue.p) is { Length: > 0 } id ? (id, clsid) : null;
                }
                finally
                {
                    PropVariantClear(ref idValue);
                }
            }
            finally
            {
                PropVariantClear(ref clsidValue);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(store);
        }
    }

    private static readonly Guid AppUserModel = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");

    /// <summary>The program's activator told, as Windows tells it; false if it couldn't be reached.</summary>
    private static bool CallActivator(Guid clsid, string appId, string arguments, IReadOnlyDictionary<string, string> inputs)
    {
        var iid = typeof(INotificationActivationCallback).GUID;
        if (CoCreateInstance(ref clsid, IntPtr.Zero, 4 /* CLSCTX_LOCAL_SERVER */, ref iid, out var instance) != 0 || instance is not INotificationActivationCallback callback) return false;
        var data = inputs.Select(i => new NOTIFICATION_USER_INPUT_DATA { Key = i.Key, Value = i.Value }).ToArray();
        try
        {
            return callback.Activate(appId, arguments, data, (uint)data.Length) >= 0;
        }
        finally
        {
            Marshal.ReleaseComObject(callback);
        }
    }

    private static bool ActivatePackage(string appId, string arguments)
    {
        try
        {
            var manager = (IApplicationActivationManager)new ApplicationActivationManager();
            try
            {
                return manager.ActivateApplication(appId, arguments, 0, out _) >= 0;
            }
            finally
            {
                Marshal.ReleaseComObject(manager);
            }
        }
        catch (COMException)
        {
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFICATION_USER_INPUT_DATA
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string Key;
        [MarshalAs(UnmanagedType.LPWStr)] public string Value;
    }

    [ComImport, Guid("53E31837-6600-4A81-9395-75CFFE746F94"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface INotificationActivationCallback
    {
        [PreserveSig] int Activate([MarshalAs(UnmanagedType.LPWStr)] string appUserModelId, [MarshalAs(UnmanagedType.LPWStr)] string invokedArgs,
            [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 3)] NOTIFICATION_USER_INPUT_DATA[] data, uint count);
    }

    [ComImport, Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")]
    private class ApplicationActivationManager { }

    [ComImport, Guid("2e941141-7f97-4756-ba1d-9decde894a3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IApplicationActivationManager
    {
        [PreserveSig] int ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string appUserModelId, [MarshalAs(UnmanagedType.LPWStr)] string arguments, int options, out uint processId);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPERTYKEY
    {
        public Guid fmtid;
        public uint pid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPVARIANT
    {
        public ushort vt, r1, r2, r3;
        public IntPtr p, p2;
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PROPERTYKEY key);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetPropertyStoreFromParsingName(string path, IntPtr bindContext, int flags, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore? store);
    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PROPVARIANT value);
    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(ref Guid clsid, IntPtr outer, uint context, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object? instance);
}

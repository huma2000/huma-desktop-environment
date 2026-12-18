using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using static Huma.Core.Native.NativeMethods;

namespace Huma.Core.Native;

/// <summary>
/// An installed app, as Windows' Apps folder lists it (what Start's "All apps" shows).
/// </summary>
/// <param name="Id">Its name in the Apps folder: the app's ID (AppUserModelID) for packaged apps and
/// most programs, a path for the others. It opens as <c>shell:AppsFolder\Id</c>.</param>
/// <param name="Name">Its name, as Start shows it.</param>
/// <param name="Folder">The Start menu folder its shortcut is in; null: at the top.</param>
/// <param name="Shortcut">Its shortcut in the Start menu's folders; null: none (packaged apps, mostly).</param>
/// <param name="Program">For a program found elsewhere than the Apps folder (see <see cref="InstalledApps.ReadMoreAsync"/>):
/// what opens it, its .exe or a desktop shortcut; then <paramref name="Id"/> is the same.</param>
/// <param name="FileName">Its program's file name without ".exe", when known ("winword"): searches find it by that too.</param>
public sealed record InstalledApp(string Id, string Name, string? Folder, string? Shortcut, string? Program = null, string? FileName = null)
{
    /// <summary>A packaged (Store) app: its ID names a package ("Publisher.App_hash!App").</summary>
    public bool Packaged => Program is null && Id.Contains('!');

    /// <summary>What opens it.</summary>
    public string OpenPath => Program ?? InstalledApps.AppsFolder + "\\" + Id;

    /// <summary>
    /// Its name in English when Windows shows it in another language: Windows' own tools have
    /// shortcuts named in English ("Event Viewer.lnk") that Windows shows translated ("Visor de
    /// eventos"). Null when the shortcut is named as the app is shown, or there's none.
    /// </summary>
    public string? EnglishName =>
        Shortcut is null || Path.GetFileNameWithoutExtension(Shortcut) is not { Length: > 0 } file
        || string.Equals(file, Name, StringComparison.OrdinalIgnoreCase) ? null : file;
}

/// <summary>A Windows setting from <see cref="InstalledApps.ReadSettingsAsync"/>.</summary>
/// <param name="Name">Its name, in Windows' language.</param>
/// <param name="English">Its name in English when that's different (null otherwise): searches find it by that too.</param>
/// <param name="Item">Its item ID, what <see cref="Launch.OpenItem"/> opens it by.</param>
public sealed record WindowsSetting(string Name, string? English, byte[] Item);

/// <summary>
/// The installed apps, from Windows' Apps folder (<c>shell:AppsFolder</c>) through the shell's own
/// libraries, so Explorer doesn't need to be running; with the Start menu's folders their
/// shortcuts are in, and their icons. The shell's objects want a single-threaded apartment: all of
/// it runs on one worker thread of its own, which ends once it has had nothing to do for a while.
/// </summary>
public static partial class InstalledApps
{
    public const string AppsFolder = "shell:AppsFolder";

    /// <summary>Windows' list of every setting by task ("All Tasks"), with names in the user's language.</summary>
    public const string AllSettings = "shell:::{ED7BA470-8E54-465E-825C-99712043E01C}";

    private const uint SIGDN_NORMALDISPLAY = 0, SIGDN_PARENTRELATIVEPARSING = 0x80018001;
    private const int SIIGBF_BIGGERSIZEOK = 0x1, SIIGBF_ICONONLY = 0x4;
    private static readonly Guid BHID_EnumItems = new("94f60519-2850-4924-aa5a-d15e84868039");

    private static readonly object Lock = new();
    private static readonly BlockingCollection<Action> Jobs = new();
    private static Thread? _worker;

    /// <summary>Every app, in no particular order. Empty if the Apps folder can't be read.</summary>
    public static Task<IReadOnlyList<InstalledApp>> ReadAsync() => OnWorker<IReadOnlyList<InstalledApp>>(Read, Array.Empty<InstalledApp>());

    /// <summary>The app's icon, about <paramref name="pixels"/> square; null if it has none.</summary>
    public static Task<BitmapSource?> IconAsync(string id, int pixels) =>
        OnWorker(() => Icon(Path.IsPathFullyQualified(id) ? id : AppsFolder + "\\" + id, pixels), null);

    /// <summary>The app's name as the Apps folder shows it; null if there's no app by that id.</summary>
    public static Task<string?> NameAsync(string id) => OnWorker(() => AppName(id), null);

    /// <summary>A shell item's icon (by its parsing name, as <see cref="ReadFolderAsync"/> gives it), about <paramref name="pixels"/> square.</summary>
    public static Task<BitmapSource?> ItemIconAsync(string path, int pixels) => OnWorker(() => Icon(path, pixels), null);

    /// <summary>
    /// The items of a shell folder, in no particular order: each one's name and its item ID (what
    /// <see cref="Launch.OpenItem"/> opens it by: items such as settings have no name that can be
    /// parsed back).
    /// </summary>
    public static Task<IReadOnlyList<(string Name, byte[] Item)>> ReadFolderAsync(string folder) =>
        OnWorker<IReadOnlyList<(string Name, byte[] Item)>>(() => ReadFolder(folder), Array.Empty<(string, byte[])>());

    /// <summary>
    /// Windows' settings by task (<see cref="AllSettings"/>): each one's name, its English name when
    /// Windows is in another language (so "feature" finds "Activar o desactivar las características
    /// de Windows"), and its item ID. The English names come from Windows' own English text, read
    /// a second time on the worker thread with English as that thread's language; without it
    /// installed, there are none.
    /// </summary>
    public static Task<IReadOnlyList<WindowsSetting>> ReadSettingsAsync() =>
        OnWorker<IReadOnlyList<WindowsSetting>>(ReadSettings, Array.Empty<WindowsSetting>());

    private static IReadOnlyList<WindowsSetting> ReadSettings()
    {
        var local = ReadFolder(AllSettings, keyed: true);
        var english = (GetUserDefaultUILanguage() & 0x3FF) == 0x09 /* English already */
            ? new Dictionary<string, string>()
            : InEnglish(() => ReadFolder(AllSettings, keyed: true))
                .Where(s => s.Key is not null).GroupBy(s => s.Key!).ToDictionary(g => g.Key, g => g.First().Name, StringComparer.OrdinalIgnoreCase);
        return local.Select(s =>
        {
            var en = s.Key is not null && english.TryGetValue(s.Key, out var name) && !string.Equals(name, s.Name, StringComparison.OrdinalIgnoreCase) ? name : null;
            return new WindowsSetting(s.Name, en, s.Item);
        }).ToList();
    }

    /// <summary>Runs <paramref name="read"/> with English as this thread's language (Windows' text in English where it has it), then puts it back.</summary>
    private static T InEnglish<T>(Func<T> read)
    {
        var before = GetThreadUILanguage();
        SetThreadPreferredUILanguages(MUI_LANGUAGE_NAME, "en-US\0\0", out _);
        SetThreadUILanguage(0x0409);
        try { return read(); }
        finally
        {
            SetThreadPreferredUILanguages(0, null, out _); // back to the process's own
            SetThreadUILanguage(before);
        }
    }

    private const uint MUI_LANGUAGE_NAME = 0x8;
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool SetThreadPreferredUILanguages(uint flags, string? languages, out uint count);
    [DllImport("kernel32.dll")] private static extern ushort SetThreadUILanguage(ushort language);
    [DllImport("kernel32.dll")] private static extern ushort GetThreadUILanguage();
    [DllImport("kernel32.dll")] private static extern ushort GetUserDefaultUILanguage();

    private static IReadOnlyList<(string Name, byte[] Item)> ReadFolder(string path) =>
        ReadFolder(path, keyed: false).Select(s => (s.Name, s.Item)).ToList();

    /// <summary>The folder's items; <paramref name="keyed"/>: with each one's parsing name too (the same whatever the language).</summary>
    private static List<(string Name, string? Key, byte[] Item)> ReadFolder(string path, bool keyed)
    {
        var found = new List<(string Name, string? Key, byte[] Item)>();
        var itemId = typeof(IShellItem).GUID;
        if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref itemId, out var folderObject) != 0 || folderObject is not IShellItem folder) return found;
        try
        {
            var handler = BHID_EnumItems;
            var enumId = typeof(IEnumShellItems).GUID;
            if (folder.BindToHandler(IntPtr.Zero, ref handler, ref enumId, out var enumObject) != 0 || enumObject is not IEnumShellItems items) return found;
            try
            {
                while (items.Next(1, out var item, out var fetched) == 0 && fetched == 1 && item is not null)
                {
                    try
                    {
                        var name = Name(item, SIGDN_NORMALDISPLAY);
                        if (!string.IsNullOrWhiteSpace(name) && IdList(item) is { } id)
                            found.Add((name, keyed ? Name(item, SIGDN_DESKTOPABSOLUTEPARSING) : null, id));
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(item);
                    }
                }
            }
            finally
            {
                Marshal.ReleaseComObject(items);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(folder);
        }
        return found;
    }

    private static Task<T> OnWorker<T>(Func<T> work, T failed)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (Lock)
        {
            Jobs.Add(() =>
            {
                try { done.TrySetResult(work()); }
                catch (Exception ex)
                {
                    Log.Error("Reading the installed apps failed", ex);
                    done.TrySetResult(failed);
                }
            });
            if (_worker is null)
            {
                _worker = new Thread(Work) { IsBackground = true, Name = "HUMA apps", Priority = ThreadPriority.BelowNormal };
                _worker.SetApartmentState(ApartmentState.STA);
                _worker.Start();
            }
        }
        return done.Task;
    }

    /// <summary>Runs what's asked; after half a minute with nothing to do, the thread (and the shell objects it loaded) goes.</summary>
    private static void Work()
    {
        while (true)
        {
            if (Jobs.TryTake(out var job, TimeSpan.FromSeconds(30)))
            {
                job();
                continue;
            }
            lock (Lock)
            {
                if (Jobs.Count > 0) continue; // asked for just now
                _worker = null;
                return;
            }
        }
    }

    private static string? AppName(string id)
    {
        var itemId = typeof(IShellItem).GUID;
        if (SHCreateItemFromParsingName(AppsFolder + "\\" + id, IntPtr.Zero, ref itemId, out var obj) != 0 || obj is not IShellItem item) return null;
        try
        {
            return Name(item, SIGDN_NORMALDISPLAY);
        }
        finally
        {
            Marshal.ReleaseComObject(item);
        }
    }

    private static IReadOnlyList<InstalledApp> Read()
    {
        var shortcuts = StartMenuShortcuts();
        var apps = new List<InstalledApp>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var itemId = typeof(IShellItem).GUID;
        if (SHCreateItemFromParsingName(AppsFolder, IntPtr.Zero, ref itemId, out var folderObject) != 0 || folderObject is not IShellItem folder)
        {
            Log.Error("Windows' Apps folder couldn't be opened");
            return apps;
        }
        try
        {
            var handler = BHID_EnumItems;
            var enumId = typeof(IEnumShellItems).GUID;
            if (folder.BindToHandler(IntPtr.Zero, ref handler, ref enumId, out var enumObject) != 0 || enumObject is not IEnumShellItems items) return apps;
            try
            {
                while (items.Next(1, out var item, out var fetched) == 0 && fetched == 1 && item is not null)
                {
                    try
                    {
                        var id = Name(item, SIGDN_PARENTRELATIVEPARSING);
                        var name = Name(item, SIGDN_NORMALDISPLAY);
                        if (string.IsNullOrEmpty(id) || string.IsNullOrWhiteSpace(name) || !seen.Add(id)) continue;
                        shortcuts.TryGetValue(name, out var place);
                        apps.Add(new InstalledApp(id, name, place.Folder, place.Shortcut));
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(item);
                    }
                }
            }
            finally
            {
                Marshal.ReleaseComObject(items);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(folder);
        }
        return apps;
    }

    /// <summary>
    /// The shortcuts in the Start menu's folders (the user's and everyone's), by the name they show,
    /// with the top folder each is in (null: at the top). That's what ties an app to its folder:
    /// the Apps folder lists a shortcut's app under the shortcut's name.
    /// </summary>
    internal static Dictionary<string, (string? Folder, string Shortcut)> StartMenuShortcuts()
    {
        var found = new Dictionary<string, (string? Folder, string Shortcut)>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.Programs), Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms) })
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(root, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).ToList(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            foreach (var file in files)
            {
                var extension = Path.GetExtension(file);
                if (!extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase) && !extension.Equals(".url", StringComparison.OrdinalIgnoreCase)
                    && !extension.Equals(".appref-ms", StringComparison.OrdinalIgnoreCase)) continue;
                var relative = Path.GetRelativePath(root, file);
                var top = relative.IndexOf('\\') is var slash and > 0 ? relative[..slash] : null;
                var name = ShownName(file, Path.GetFileNameWithoutExtension(file));
                if (name.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) name = name[..^extension.Length];
                var folderName = top is null ? null : ShownName(Path.Combine(root, top), top);
                found.TryAdd(name, (folderName, file)); // the user's own first
            }
        }
        return found;
    }

    /// <summary>
    /// The name the shell shows for a file or folder: its own, unless a desktop.ini gives it a
    /// translated one (Windows' own folders and shortcuts do): the folder's own for a folder, the
    /// one next to it for a file. Read here rather than asked of the shell, which is slow for
    /// hundreds of shortcuts.
    /// </summary>
    private static string ShownName(string path, string plain)
    {
        var isFolder = Directory.Exists(path);
        var ini = isFolder ? Path.Combine(path, "desktop.ini") : Path.Combine(Path.GetDirectoryName(path) ?? "", "desktop.ini");
        if (!File.Exists(ini)) return plain;
        try
        {
            var section = isFolder ? ".ShellClassInfo" : "LocalizedFileNames";
            var key = isFolder ? "LocalizedResourceName" : Path.GetFileName(path);
            string? current = null;
            foreach (var raw in File.ReadLines(ini))
            {
                var line = raw.Trim();
                if (line.StartsWith('[') && line.EndsWith(']')) { current = line[1..^1]; continue; }
                if (!section.Equals(current, StringComparison.OrdinalIgnoreCase)) continue;
                var equals = line.IndexOf('=');
                if (equals <= 0 || !line[..equals].Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) continue;
                var value = line[(equals + 1)..].Trim();
                if (!value.StartsWith('@')) return value.Length > 0 ? value : plain;
                var text = new System.Text.StringBuilder(260);
                return SHLoadIndirectString(Environment.ExpandEnvironmentVariables(value), text, text.Capacity, IntPtr.Zero) == 0 && text.Length > 0
                    ? text.ToString()
                    : plain;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return plain;
    }

    private static BitmapSource? Icon(string path, int pixels)
    {
        var iid = typeof(IShellItemImageFactory).GUID;
        if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out var obj) != 0 || obj is not IShellItemImageFactory factory) return null;
        try
        {
            if (factory.GetImage(new SIZE { cx = pixels, cy = pixels }, SIIGBF_ICONONLY | SIIGBF_BIGGERSIZEOK, out var bitmap) != 0 || bitmap == IntPtr.Zero) return null;
            try { return Thumbnails.FromHBitmap(bitmap); }
            finally { DeleteObject(bitmap); }
        }
        finally
        {
            Marshal.ReleaseComObject(factory);
        }
    }

    /// <summary>The item's absolute item ID, copied out of the shell's memory.</summary>
    private static byte[]? IdList(IShellItem item)
    {
        if (SHGetIDListFromObject(item, out var pidl) != 0 || pidl == IntPtr.Zero) return null;
        try
        {
            var bytes = new byte[ILGetSize(pidl)];
            Marshal.Copy(pidl, bytes, 0, bytes.Length);
            return bytes;
        }
        finally
        {
            Marshal.FreeCoTaskMem(pidl);
        }
    }

    private static string? Name(IShellItem item, uint how)
    {
        if (item.GetDisplayName(how, out var text) != 0 || text == IntPtr.Zero) return null;
        try { return Marshal.PtrToStringUni(text); }
        finally { Marshal.FreeCoTaskMem(text); }
    }

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        [PreserveSig] int BindToHandler(IntPtr bindContext, ref Guid handler, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object? result);
        [PreserveSig] int GetParent(out IntPtr parent);
        [PreserveSig] int GetDisplayName(uint how, out IntPtr name);
        [PreserveSig] int GetAttributes(uint mask, out uint attributes);
        [PreserveSig] int Compare(IntPtr other, uint hint, out int order);
    }

    [ComImport, Guid("70629033-e363-4a28-a567-0db78006e6d7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumShellItems
    {
        [PreserveSig] int Next(uint count, [MarshalAs(UnmanagedType.Interface)] out IShellItem? item, out uint fetched);
    }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr bitmap);
    }

    [DllImport("shell32.dll")] private static extern int SHGetIDListFromObject([MarshalAs(UnmanagedType.IUnknown)] object item, out IntPtr pidl);
    [DllImport("shell32.dll")] private static extern uint ILGetSize(IntPtr pidl);

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int SHLoadIndirectString(string source, System.Text.StringBuilder output, int size, IntPtr reserved);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr bindCtx, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object? item);
}

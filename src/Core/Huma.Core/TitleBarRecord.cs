using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Huma.Core;

/// <summary>
/// Which other programs' windows HUMA has changed (a title bar tinted, or taken off for a Haiku
/// tab), kept in a file as they change, so a HUMA that ends without cleaning up (a crash, killed in
/// the task manager) never leaves a window without its title bar: a watchdog process
/// (<c>Huma.exe --title-bar-watchdog &lt;pid&gt;</c>) puts everything back when HUMA ends, and the
/// next HUMA does it at start if the watchdog couldn't. A window is only put back if it's still the
/// same window (same process, same class): window handles are reused.
/// No WPF here: the watchdog process never loads it.
/// </summary>
public static class TitleBarRecord
{
    public const string WatchdogArgument = "--title-bar-watchdog";
    private const long WS_CAPTION = 0x00C00000;
    private const uint DWMWA_COLOR_DEFAULT = 0xFFFFFFFF;

    /// <summary>A changed window: its handle, process and class (to know it again), and whether its caption is off.</summary>
    public sealed record Entry(long Hwnd, int Pid, string Class, bool CaptionOff);

    private static readonly Dictionary<long, Entry> Changed = new();
    private static readonly object Gate = new();
    private static bool _watchdogStarted;

    internal static string FilePath => Path.Combine(HumaPaths.DataFolder, "title-bars.json");

    /// <summary>A window tinted (<paramref name="captionOff"/> false) or with its caption taken off: written down before anything is changed.</summary>
    public static void Add(IntPtr hwnd, bool captionOff)
    {
        lock (Gate)
        {
            var key = hwnd.ToInt64();
            // Once off, a caption stays written down until it's back on (a tint on top doesn't change that).
            var off = captionOff || (Changed.TryGetValue(key, out var known) && known.CaptionOff);
            Changed[key] = new Entry(key, ProcessOf(hwnd), ClassOf(hwnd), off);
            Save();
        }
        StartWatchdog();
    }

    /// <summary>The window's caption is back on (it may still be tinted).</summary>
    public static void CaptionBack(IntPtr hwnd)
    {
        lock (Gate)
        {
            if (!Changed.TryGetValue(hwnd.ToInt64(), out var known)) return;
            Changed[known.Hwnd] = known with { CaptionOff = false };
            Save();
        }
    }

    /// <summary>The window is as Windows made it again (or gone).</summary>
    public static void Remove(IntPtr hwnd)
    {
        lock (Gate)
        {
            if (Changed.Remove(hwnd.ToInt64())) Save();
        }
    }

    private static void Save()
    {
        try
        {
            if (Changed.Count == 0)
            {
                if (File.Exists(FilePath)) File.Delete(FilePath);
                return;
            }
            Directory.CreateDirectory(HumaPaths.DataFolder);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(Changed.Values.ToList()));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception ex)
        {
            Log.Error("Writing down the changed title bars failed", ex);
        }
    }

    internal static List<Entry> Load()
    {
        try
        {
            return File.Exists(FilePath) ? JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(FilePath)) ?? new() : new();
        }
        catch (Exception ex)
        {
            Log.Error("Reading the changed title bars failed", ex);
            return new();
        }
    }

    /// <summary>The style with the caption back on (only what was taken off; whatever else the program changed since stays).</summary>
    internal static long WithCaption(long style) => style | WS_CAPTION;

    /// <summary>Still the window that was changed: same process and class (handles are reused).</summary>
    internal static bool SameWindow(Entry entry, int pid, string cls) => entry.Pid == pid && entry.Class == cls;

    /// <summary>
    /// Puts back every window a HUMA that's gone left changed: its caption, and Windows' own title
    /// bar colours and corners. Run by the watchdog, and by HUMA at start.
    /// </summary>
    public static void Repair()
    {
        var entries = Load();
        foreach (var entry in entries)
        {
            var hwnd = new IntPtr(entry.Hwnd);
            if (!IsWindow(hwnd) || !SameWindow(entry, ProcessOf(hwnd), ClassOf(hwnd))) continue;
            try
            {
                if (entry.CaptionOff) ShowCaption(hwnd);
                ResetColours(hwnd);
            }
            catch (Exception ex)
            {
                Log.Error("A title bar couldn't be put back", ex);
            }
        }
        lock (Gate) Changed.Clear();
        try { if (File.Exists(FilePath)) File.Delete(FilePath); }
        catch (Exception ex) { Log.Error("Removing the list of changed title bars failed", ex); }
    }

    /// <summary>Gives a window its caption back and makes Windows lay it out again.</summary>
    public static void ShowCaption(IntPtr hwnd)
    {
        if (AdminWindows.Handles(hwnd) && AdminWindows.SetCaption(hwnd, on: true)) return; // run as administrator: the helper does it
        var style = GetWindowLongPtr(hwnd, -16).ToInt64();
        if ((style & WS_CAPTION) != WS_CAPTION) SetWindowLongPtr(hwnd, -16, new IntPtr(WithCaption(style)));
        SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0004 | 0x0010 | 0x0020); // NOSIZE NOMOVE NOZORDER NOACTIVATE FRAMECHANGED
    }

    /// <summary>Windows' own caption, text and border colours and corners again.</summary>
    public static void ResetColours(IntPtr hwnd)
    {
        var none = DWMWA_COLOR_DEFAULT;
        DwmSetWindowAttribute(hwnd, 35, ref none, sizeof(uint)); // DWMWA_CAPTION_COLOR
        DwmSetWindowAttribute(hwnd, 36, ref none, sizeof(uint)); // DWMWA_TEXT_COLOR
        DwmSetWindowAttribute(hwnd, 34, ref none, sizeof(uint)); // DWMWA_BORDER_COLOR
        var round = 0u;
        DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(uint)); // DWMWA_WINDOW_CORNER_PREFERENCE: default
    }

    // ------------------------------------------------------------ the watchdog

    private static void StartWatchdog()
    {
        if (_watchdogStarted || Environment.ProcessPath is not { } exe) return;
        _watchdogStarted = true;
        try
        {
            Process.Start(new ProcessStartInfo(exe, $"{WatchdogArgument} {Environment.ProcessId}") { UseShellExecute = false, CreateNoWindow = true })?.Dispose();
        }
        catch (Exception ex)
        {
            Log.Error("Starting the title bars' watchdog failed", ex);
        }
    }

    /// <summary>In the watchdog process: waits for HUMA to end, then puts back what it left changed.</summary>
    public static int RunWatchdog(string[] args)
    {
        var i = Array.IndexOf(args, WatchdogArgument);
        if (i < 0 || i + 1 >= args.Length || !int.TryParse(args[i + 1], out var pid)) return 1;
        try
        {
            using var main = Process.GetProcessById(pid);
            main.WaitForExit();
        }
        catch (ArgumentException)
        {
            // Already gone.
        }
        // Ended cleanly: it put everything back and the list is gone. Started again: that HUMA repairs at start.
        if (!File.Exists(FilePath)) return 0;
        Thread.Sleep(500);
        if (Mutex.TryOpenExisting(HumaInstance.MutexName, out var running))
        {
            running.Dispose();
            return 0;
        }
        Repair();
        return 0;
    }

    // ------------------------------------------------------------ native

    internal static int ProcessOf(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out var pid);
        return (int)pid;
    }

    internal static string ClassOf(IntPtr hwnd)
    {
        var name = new StringBuilder(256);
        GetClassName(hwnd, name, name.Capacity);
        return name.ToString();
    }

    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);
    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref uint value, int size);
}

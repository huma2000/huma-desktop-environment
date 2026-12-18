using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace MagicWheel.Services;

/// <summary>
/// The last texts copied, newest first, for the menu's clipboard slice. Kept in memory only (never
/// written anywhere) and only while on; what password managers mark as not to be kept is skipped.
/// </summary>
internal sealed class ClipboardRing : IDisposable
{
    public const int Capacity = 10;
    private const int MaxLength = 100_000;
    private const int WM_CLIPBOARDUPDATE = 0x031D;

    private readonly HwndSource _window;
    private readonly List<string> _texts = new();
    private readonly uint _excluded = RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
    private readonly uint _noHistory = RegisterClipboardFormat("CanIncludeInClipboardHistory");

    public ClipboardRing()
    {
        _window = new HwndSource(new HwndSourceParameters("HUMA clipboard ring") { ParentWindow = new IntPtr(-3), WindowStyle = 0 });
        _window.AddHook(Hook);
        if (!AddClipboardFormatListener(_window.Handle)) Log.Error("Following the clipboard isn't possible");
    }

    public IReadOnlyList<string> Texts => _texts;

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_CLIPBOARDUPDATE) Read();
        return IntPtr.Zero;
    }

    private void Read()
    {
        try
        {
            if (IsClipboardFormatAvailable(_excluded)) return;
            if (IsClipboardFormatAvailable(_noHistory) && Clipboard.GetData("CanIncludeInClipboardHistory") is System.IO.MemoryStream flag && flag.Length >= 4
                && BitConverter.ToInt32(flag.ToArray(), 0) == 0) return;
            if (!Clipboard.ContainsText()) return;
            Add(Clipboard.GetText());
        }
        catch (Exception ex) when (ex is COMException or ExternalException)
        {
            // Another program has the clipboard open just now: this copy isn't kept.
        }
    }

    internal void Add(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxLength) return;
        _texts.Remove(text);
        _texts.Insert(0, text);
        if (_texts.Count > Capacity) _texts.RemoveAt(_texts.Count - 1);
    }

    /// <summary>Puts <paramref name="text"/> on the clipboard; false if another program holds it.</summary>
    public static bool Put(string text)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                Clipboard.SetText(text);
                return true;
            }
            catch (Exception ex) when (ex is COMException or ExternalException)
            {
                Thread.Sleep(40);
            }
        }
        Log.Error("Putting a text on the clipboard failed: another program holds it");
        return false;
    }

    /// <summary>A text as a slice shows it: its first line, short.</summary>
    public static string Title(string text)
    {
        var line = text.Trim().Split('\n', 2)[0].Trim();
        return line.Length <= 28 ? line : line[..27].TrimEnd() + "…";
    }

    public void Dispose()
    {
        RemoveClipboardFormatListener(_window.Handle);
        _window.Dispose();
        _texts.Clear();
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool AddClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormat(string name);
    [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
}

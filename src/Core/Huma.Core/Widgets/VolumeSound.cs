using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Huma.Core.Widgets;

/// <summary>
/// A short sound at the new volume, to hear how loud it is: Windows' default beep (the one its own
/// volume slider makes), or, where the user's sounds have none, a file Windows brings.
/// </summary>
internal static class VolumeSound
{
    /// <summary>After the wheel's last notch: one sound, not one a notch.</summary>
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(250);

    private static DispatcherTimer? _soon;

    /// <summary>Plays it; tests put their own.</summary>
    internal static Action<string> Player { get; set; } = file => PlaySound(file, IntPtr.Zero, SND_FILENAME | SND_ASYNC | SND_NODEFAULT | SND_SYSTEM);

    /// <summary>Once the level has stopped changing.</summary>
    public static void Soon()
    {
        if (_soon is null)
        {
            _soon = new DispatcherTimer { Interval = Pause };
            _soon.Tick += (_, _) => Now();
        }
        _soon.Stop();
        _soon.Start();
    }

    /// <summary>Now, over the one before if it still sounds; nothing while muted or at 0.</summary>
    public static void Now()
    {
        _soon?.Stop();
        if (Audio.Master() is not { Muted: false, Level: > 0 }) return;
        if (Choose(Chosen(), File.Exists) is { } file) Player(file);
    }

    /// <summary>The beep of the user's sounds; null if they have none.</summary>
    private static string? Chosen()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"AppEvents\Schemes\Apps\.Default\.Default\.Current");
            return key?.GetValue(null) as string;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    /// <summary><paramref name="chosen"/> if it's a file on this computer, or the first of Windows' that's there.</summary>
    internal static string? Choose(string? chosen, Func<string, bool> exists)
    {
        var media = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media");
        var own = string.IsNullOrWhiteSpace(chosen) ? null : Environment.ExpandEnvironmentVariables(chosen);
        if (own is not null && (own.StartsWith(@"\\", StringComparison.Ordinal) || !Path.IsPathFullyQualified(own))) own = null;
        return new[] { own, Path.Combine(media, "Windows Background.wav"), Path.Combine(media, "ding.wav") }.FirstOrDefault(f => f is not null && exists(f));
    }

    private const uint SND_ASYNC = 0x1, SND_NODEFAULT = 0x2, SND_FILENAME = 0x20000, SND_SYSTEM = 0x200000; // the last: at the system sounds' level

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PlaySound(string sound, IntPtr module, uint flags);
}

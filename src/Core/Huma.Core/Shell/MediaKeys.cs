using System.Runtime.InteropServices;
using System.Windows.Interop;
using Huma.Core.Widgets;

namespace Huma.Core.Native;

/// <summary>
/// The keyboard's volume and media keys when Explorer isn't there to answer them (HDE as the
/// shell, v0.34). A key no window takes becomes WM_APPCOMMAND, which Windows hands to the shell
/// hook (HSHELL_APPCOMMAND); Explorer turns the volume or tells the player, and shows its overlay.
/// Without Explorer nobody does, so HDE does it, with an overlay of its own (<see cref="KeyOverlay"/>).
/// While Explorer's taskbar runs, nothing here acts: Explorer does it already.
/// </summary>
public static class MediaKeys
{
    /// <summary>The app commands answered (winuser.h's APPCOMMAND_* values).</summary>
    public enum Key
    {
        None = 0,
        VolumeMute = 8, VolumeDown = 9, VolumeUp = 10,
        Next = 11, Previous = 12, Stop = 13, PlayPause = 14,
        Play = 46, Pause = 47,
    }

    private const int HSHELL_APPCOMMAND = 12;

    /// <summary>Windows' own step: 2% a press.</summary>
    public const float Step = 0.02f;

    private static HwndSource? _window;
    private static int _shellHook;

    public static void Start()
    {
        if (_window is not null) return;
        _window = new HwndSource(new HwndSourceParameters("HUMA media keys")
        {
            WindowStyle = unchecked((int)0x80000000), // a popup, never shown (the shell hook needs a top-level window)
            ExtendedWindowStyle = 0x80, // WS_EX_TOOLWINDOW
            Width = 0, Height = 0,
        });
        _shellHook = (int)RegisterWindowMessage("SHELLHOOK");
        _window.AddHook(OnMessage);
        if (!RegisterShellHookWindow(_window.Handle)) Log.Error("Windows didn't let HUMA answer the volume and media keys");
    }

    public static void Stop()
    {
        if (_window is null) return;
        DeregisterShellHookWindow(_window.Handle);
        _window.Dispose();
        _window = null;
    }

    /// <summary>The key in a shell hook's HSHELL_APPCOMMAND (GET_APPCOMMAND_LPARAM: the high word without the device bits); None for others.</summary>
    public static Key Of(IntPtr lParam)
    {
        var command = (int)(((long)lParam >> 16) & 0x0FFF);
        return Enum.IsDefined(typeof(Key), command) ? (Key)command : Key.None;
    }

    /// <summary>The level after a press: Windows' 2% steps, on the step (a level between two goes to the next one).</summary>
    public static float Stepped(float level, bool up)
    {
        var steps = level / Step;
        var next = up ? MathF.Floor(steps + 0.001f) + 1 : MathF.Ceiling(steps - 0.001f) - 1;
        return Math.Clamp(next * Step, 0f, 1f);
    }

    private static IntPtr OnMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != _shellHook || _shellHook == 0 || (int)wParam != HSHELL_APPCOMMAND) return IntPtr.Zero;
        var key = Of(lParam);
        if (key == Key.None || TrayService.ExplorerTray() != IntPtr.Zero) return IntPtr.Zero;
        try
        {
            Answer(key);
        }
        catch (Exception ex)
        {
            Log.Error($"Answering the {key} key failed", ex);
        }
        handled = true;
        return (IntPtr)1; // taken, as Explorer answers
    }

    private static void Answer(Key key)
    {
        switch (key)
        {
            case Key.VolumeUp or Key.VolumeDown or Key.VolumeMute:
                if (Audio.Master() is not { } now) return;
                if (key == Key.VolumeMute) Audio.SetMuted(!now.Muted);
                else
                {
                    if (now.Muted) Audio.SetMuted(false); // as Windows: a volume key unmutes
                    Audio.SetLevel(Stepped(now.Level, key == Key.VolumeUp));
                }
                if (Audio.Master() is { } after) KeyOverlay.ShowVolume(after.Level, after.Muted);
                break;
            default:
                _ = MediaAsync(key);
                break;
        }
    }

    private static async Task MediaAsync(Key key)
    {
        var playing = await MediaSessions.ReadAsync();
        if (playing is null) return;
        // Play, Pause and Stop only toggle when they'd change something.
        if ((key == Key.Play && playing.IsPlaying) || (key is Key.Pause or Key.Stop && !playing.IsPlaying)) return;
        var command = key switch
        {
            Key.Next => MediaCommand.Next,
            Key.Previous => MediaCommand.Previous,
            _ => MediaCommand.PlayPause,
        };
        if (!await MediaSessions.SendAsync(command, playing.App)) return;
        await Task.Delay(400); // the player tells Windows a moment later
        var now = await MediaSessions.ReadAsync() ?? playing;
        _window?.Dispatcher.BeginInvoke(() => KeyOverlay.ShowMedia(now.Title, now.Artist, now.IsPlaying));
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] private static extern bool RegisterShellHookWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool DeregisterShellHookWindow(IntPtr hwnd);
}

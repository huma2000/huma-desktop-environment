namespace Huma.Core;

/// <summary>HDE's own virtual desktops (as the shell, without Explorer), as the Shell module keeps them.</summary>
public interface IOwnDesktops
{
    int Count { get; }
    int Current { get; }
    Guid IdOf(int index);
    string NameOf(int index);
    void Rename(int index, string name);
    void SwitchTo(int index);
    void Add();
    void CloseCurrent();
    /// <summary>The window to another desktop, without going there.</summary>
    bool SendTo(IntPtr hwnd, int target);
    /// <summary>The window to another desktop, going there with it.</summary>
    bool MoveWindow(IntPtr hwnd, int target);
    int? DesktopOf(IntPtr hwnd);
    /// <summary>The window is on another desktop (hidden by HDE).</summary>
    bool IsAway(IntPtr hwnd);
    /// <summary>The window (with its dialogs) shown on every desktop.</summary>
    void Pin(IntPtr hwnd);
}

/// <summary>
/// HDE's own virtual desktops, for code that isn't the Shell module (Windows' desktops' wrappers,
/// app sets): running only while the Shell module runs them, as the shell without Explorer.
/// </summary>
public static class OwnDesktops
{
    private static IOwnDesktops? _provider;

    /// <summary>The Shell module started (a provider) or stopped (null) them.</summary>
    public static void Provide(IOwnDesktops? provider)
    {
        _provider = provider;
        Changed?.Invoke();
    }

    /// <summary>HDE's own desktops are in use (instead of Windows').</summary>
    public static bool Running => _provider is not null;

    /// <summary>The desktops, or the current one, changed.</summary>
    public static event Action? Changed;

    /// <summary>Called by the provider when its desktops changed.</summary>
    public static void RaiseChanged() => Changed?.Invoke();

    public static int Count => _provider?.Count ?? 1;
    public static int Current => _provider?.Current ?? 0;
    public static Guid IdOf(int index) => _provider?.IdOf(index) ?? Guid.Empty;
    public static string NameOf(int index) => _provider?.NameOf(index) ?? "";
    public static void Rename(int index, string name) => _provider?.Rename(index, name);
    public static void SwitchTo(int index) => _provider?.SwitchTo(index);
    public static void Add() => _provider?.Add();
    public static void CloseCurrent() => _provider?.CloseCurrent();
    public static bool SendTo(IntPtr hwnd, int target) => _provider?.SendTo(hwnd, target) == true;
    public static bool MoveWindow(IntPtr hwnd, int target) => _provider?.MoveWindow(hwnd, target) == true;
    public static int? DesktopOf(IntPtr hwnd) => _provider?.DesktopOf(hwnd);
    public static bool IsAway(IntPtr hwnd) => _provider?.IsAway(hwnd) == true;
    public static void Pin(IntPtr hwnd) => _provider?.Pin(hwnd);
}

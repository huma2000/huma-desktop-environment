using System.Windows;

namespace Huma.Core;

/// <summary>A page in HUMA's settings window, given by a module (see <see cref="IHumaModule.SettingsPages"/>).</summary>
/// <param name="Id">Stable name, used to open the window on this page ("jardines").</param>
/// <param name="Title">Shown in the window's navigation list, in the interface language.</param>
/// <param name="Create">Makes the page's content, on the UI thread, once each time the window opens.</param>
public sealed record SettingsPage(string Id, string Title, Func<FrameworkElement> Create);

/// <summary>
/// HUMA's one settings window, as modules see it: open it on a page, and know when it comes to
/// the front (to show what changed meanwhile) or closes. The host provides the window.
/// </summary>
public static class HumaSettings
{
    /// <summary>Set by the host: opens (or brings forward) the settings window on a page; null: the first page.</summary>
    public static Action<string?>? OpenHandler { get; set; }

    /// <summary>The window came to the front: pages refresh what may have changed meanwhile.</summary>
    public static event Action? Activated;

    /// <summary>The window closed: pages are let go.</summary>
    public static event Action? Closed;

    /// <summary>Opens the settings window on a page (created at once, so the page can be adjusted right after).</summary>
    public static void Open(string? pageId = null) => OpenHandler?.Invoke(pageId);

    /// <summary>For the host's window.</summary>
    public static void RaiseActivated() => Activated?.Invoke();

    /// <summary>For the host's window.</summary>
    public static void RaiseClosed() => Closed?.Invoke();
}

namespace Huma.Core;

/// <summary>
/// What the panels of different modules need to know of each other, without one module loading
/// another: the commands that open them (each offered only while its module runs, see
/// <see cref="HumaActions.Offers"/>), and whether quick settings is open.
/// </summary>
public static class ShellPanels
{
    /// <summary>Quick settings (the QuickSettings module): Win+A as the shell, and an action anywhere.</summary>
    public const string QuickSettingsCommand = "huma.quicksettings";

    /// <summary>The notification center (the Shell module, as the shell without Explorer).</summary>
    public const string NotificationsCommand = "huma.notifications";

    /// <summary>Showing a window on every desktop or not (the Shell module, HDE's own desktops).</summary>
    public const string PinCommand = "huma.desktops.pin";

    /// <summary>Quick settings is open now (the brightness overlay then stays away: the panel shows the level).</summary>
    public static bool QuickSettingsOpen { get; set; }

    /// <summary>
    /// Puts a button for an action on the first dock, unless a dock already has one (the docks
    /// module answers; false: there is no dock). Null: the docks module isn't running.
    /// </summary>
    public static Func<HumaAction, bool>? AddToDock { get; set; }

    /// <summary>The same for one of HDE's widgets, beside the start button.</summary>
    public static Func<Widgets.WidgetKind, bool>? AddWidgetToDock { get; set; }
}

using Gardens.Models;

namespace Gardens.Services;

/// <summary>Gardens' mouse gestures in words, for its menus and settings.</summary>
public static class MouseGestures
{
    /// <summary>"Ctrl + double-click with the left button" style description of a mouse gesture.</summary>
    public static string Describe(MouseGestureSetting g, bool drag)
    {
        if (!g.Enabled) return Loc.Get("GestureOff");
        var button = Loc.Get("MouseButton" + g.Button);
        var action = drag ? Loc.Format("GestureDrag", button) : Loc.Format(g.Click == ClickKind.Click ? "GestureClick" : "GestureDoubleClick", button);
        var mods = Gestures.FormatModifiers(Gestures.ParseModifiers(g.Modifiers));
        return mods.Length > 0 ? $"{mods} + {action}" : action;
    }
}

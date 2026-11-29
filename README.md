# Jardines

Organize your Windows desktop icons into **gardens**: labeled, translucent areas that keep
related icons together. *Jardín / jardines* is Spanish for *garden / gardens*.

The interface is available in **English** and **Spanish**. It follows your Windows display
language by default; change it from the tray menu → *Language / Idioma*.

## Features (v0.7)

| Feature | How to use it |
|---|---|
| **Gardens** | Tray icon → *New garden*. Drag the title bar to move it and drag the edges to resize. Right-click the title for options. |
| **Draw a garden** | Right-drag on empty desktop space to draw a new garden. Icons inside the area you draw join it. Press Esc while drawing to cancel. A plain right-click still opens the normal desktop menu. Switch it off from the tray → *Right-drag on the desktop draws a new garden*. |
| **Put icons in a garden** | Drag desktop icons into the garden. Files dropped from Explorer land on the desktop inside the garden too. |
| **Take icons out** | Drag them out of the garden onto the desktop. |
| **Move between gardens** | Drag an icon from one garden to another. Drag within a garden to reorder. |
| **Real icons** | Icons in a garden are your normal desktop icons. Open, rename, right-click menus (Explorer, Directory Opus, …), multi-select: it all works as usual. |
| **Folder portals** | Tray → *New folder portal…* shows a live view of any folder. Double-click the title to roll it up; hover to peek. Drop files on a portal to move them into its folder (copy if it's on another drive; hold Ctrl to copy, Shift to move, like Explorer). Drop on a folder inside the portal to put them there. |
| **Roll up** | Double-click a garden's title (or right-click → *Roll up*) to fold it to its title bar; hover over the title to peek at its icons. Works for standard gardens and portals. |
| **Scrolling gardens** | Right-click a garden → *When icons don't fit* → *Scroll* keeps its size instead of growing. Scroll with the mouse wheel over the garden (it glides from row to row) or drag its scrollbar. |
| **Appearance** | Right-click a garden → *Appearance*: color (*Automatic* follows the light/dark theme), background opacity, **blurred background** (the wallpaper, frosted), and the **title**: font, size, bold, alignment, an icon (any picture, or any file's icon), or *Hide title* (a thin grip that shows the title on hover). |
| **Settings window** | Tray → *Settings…* (or *Settings…* in a garden's menu): every option in one place. The *Gardens* tab edits each garden; changes apply as you make them. |
| **Icon style** | Right-click a garden → *Icon style*. *Desktop icons* are your real icons at Explorer's size. *Drawn by Jardines* gives that garden its own icon size, labels and list/details view: the real icons wait off screen (parked, see below) while the garden draws them. Double-click opens, right-click shows the normal Windows menu (plus *Remove from garden*), drag icons in, or drag them out onto the desktop. |
| **Item views** | Portals and drawn gardens: *Appearance* → *View* (icons, list, details), *Icon size* and *Labels* (show or hide names, up to 1–3 lines). |
| **Lock** | Right-click → *Lock position and size*. A locked garden can't be moved or resized, and scrolls instead of growing. |
| **Snapping** | Gardens snap to screen edges and to each other while you move or resize them; a grid is optional. Tray → *Snap gardens*. Hold **Alt** to move freely. |
| **Theme** | Tray → *Theme*: same as Windows, light or dark. Text on each garden picks the color that reads best on it. |
| **Desktop icon size** | Tray → *Desktop icon size* (small, medium, large). This is Explorer's own setting, so it applies to every desktop icon; for one garden only, use the *Drawn by Jardines* icon style. |
| **Icons move out of the way** | Move, resize or create a garden over loose icons and they are moved to the nearest free spot, so nothing hides behind a garden. Tray → *Move icons out of a garden's way* turns it off. |
| **Quick-hide** | **Ctrl + double-click** empty desktop space to hide or show all gardens and icons. Tray → *Quick-hide on the desktop* switches to Shift/Alt + double-click, plain double-click, or off. When a key is required, Jardines swallows that double-click so other desktop tools don't also react. |
| **Auto-sort rules** | Right-click a garden → *Auto-sort rules…* (e.g. `.pdf, .docx, folder`). New desktop items that match go straight into that garden. |
| **Sorting** | Right-click a garden → *Sort icons* (name, type or date). |
| **Layout snapshots** | Tray → *Layout snapshots* saves and restores the whole layout. |
| **Multi-monitor layouts** | Gardens remember their position separately for every display setup (which monitors, resolution, scaling). Plug in or remove a monitor and each garden goes back to where you left it in that setup. A setup it hasn't seen before keeps the same relative spot, or moves to the primary monitor if its monitor is gone. Tray → *Display layouts*. |
| **Start with Windows** | Tray → *Start with Windows*. |

## How it works

A garden never hides anything. Its icons stay ordinary desktop icons; Jardines only
**positions** them inside the garden, through Explorer's documented desktop folder view
(`IFolderView`). Each garden has two layers:

- a **backdrop** (the colored panel) drawn *behind* the icons, between them and the wallpaper;
- the **chrome** (title bar and frame) above them. Its body is see-through and click-through,
  so the mouse goes straight to the real icons.

Membership follows the icons: an icon you drop inside a garden joins it, one you drag out
leaves it. Gardens grow taller automatically when their icons don't fit.

Jardines doesn't keep re-reading every icon. It listens for the change events Explorer's
desktop icon list raises (icons added, removed, moved, renamed) and for mouse releases on the
desktop, then takes one look. A slow poll every few seconds is only a safety net.

Icons a garden isn't showing right now (it's rolled up, they're scrolled out of view, or the
garden draws them itself) are **parked**: moved to a fixed spot far below every monitor. They're still ordinary desktop
icons; nobody can see them there.

**Crash-safe:** no file is ever hidden or moved. If Jardines stops, your icons are normal desktop
icons. Parked icons are always brought back into view:

- when Jardines exits (tray → *Exit*);
- by a small **watchdog** process (`Jardines.exe --watchdog`) if Jardines crashes or is killed;
- at the next start, which also brings back any icon it finds at the parking spot.

When Windows signs out or shuts down, Jardines brings parked icons back (and switches quick-hidden
icons back on) before Explorer saves the desktop layout. If quick-hide had the desktop icons
switched off when Jardines died, the watchdog or the next start switches them back on (you can
also do it by hand: desktop right-click → View → Show desktop icons). Only if Jardines and the
watchdog are both stopped at once (a power cut) do parked icons wait for Jardines to start again.

**Blurred backgrounds** can't use Windows' own acrylic effect: a standard garden is drawn behind
the desktop icons, where that effect doesn't reach. Jardines blurs the wallpaper itself, read per
monitor with its fit mode (fill, fit, stretch, tile, center, span), and repaints when it changes.

Requirements on the desktop: **Auto arrange icons** and **Align icons to grid** must be off
(desktop right-click → View). Jardines offers to turn them off on first start, and shows a
warning in the tray menu while Auto arrange is on.

## Build and run

Requirements: Windows 10/11 and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet build
dotnet run --project src/Jardines
```

Settings, snapshots and the error log live in `%APPDATA%\Jardines\`.
`Jardines.exe --diag` writes a read-only report of what Jardines sees on the desktop to
`%APPDATA%\Jardines\diag.txt`, plus `diag-blur.png`, a preview of a blurred garden background. `Jardines.exe --diag-park` checks that this Windows version keeps
icons parked (it parks one icon for a moment and puts it back exactly where it was).

## Translations

All interface text lives in `src/Jardines/Resources/Strings.resx` (English) and
`Strings.es.resx` (Spanish). Both are generated from one table in `tools/make_resx.py`, so
every language always has the same keys:

```powershell
python tools/make_resx.py src/Jardines/Resources
```

To add a language: add a column to the table (and a `write(...)` line), then add the language
to `Loc.Languages` in `src/Jardines/Services/Loc.cs` and to `SatelliteResourceLanguages` in
`Jardines.csproj`.

## Project layout

```
src/Jardines/
  App.xaml(.cs)              startup, single instance, wiring
  Models/AppConfig.cs        gardens + settings (serialized to config.json)
  Resources/Strings*.resx    interface text (English, Spanish)
  Services/
    GardenManager.cs         gardens, icon membership + arrangement, rules, snapshots
    DesktopIcons.cs          reads/moves real desktop icons (IFolderView)
    BackdropHost.cs          garden backdrops on their own thread
    DisplaySetup.cs          monitor setups + per-setup garden placement
    DesktopWatcher.cs        reacts to new/renamed/deleted desktop files
    DesktopMouseHook.cs      desktop gestures (quick-hide, right-drag to draw), on its own thread
    DesktopHitTest.cs        icon/garden rectangles the mouse hook reads without the UI thread
    DesktopChangeMonitor.cs  Explorer desktop change events (replaces constant polling)
    PortalDrop.cs            copy/move files dropped onto a portal
    IconParking.cs           parking hidden icons off screen + bringing them back
    Watchdog.cs              brings parked/hidden icons back if Jardines dies
    Theme.cs                 light/dark theme, menu colors, text contrast
    WallpaperBlur.cs         blurred copy of the wallpaper for frosted backgrounds
    Snapping.cs              snapping gardens to edges, each other and a grid
    GardenOptions.cs         choices shared by garden menus and the settings window
    Loc.cs                   language selection + string lookup
    TrayIcon.cs              notification-area menu
    ConfigStore.cs           JSON persistence + snapshots
  Native/                    Win32 / shell interop, backdrop window
  Views/GardenWindow.xaml    the garden chrome (and the items of gardens that draw them)
  Views/SettingsWindow.xaml  the settings window
tools/make_resx.py           generates the .resx translation files
```

See [ROADMAP.md](ROADMAP.md) for what's planned next.

## License

[BSD 3-Clause](LICENSE).

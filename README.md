# Jardines

Organize your Windows desktop into **fences**: labeled, translucent areas that group your
desktop icons. Jardines is an independent, open project inspired by desktop-organizer tools
such as Stardock Fences. It is not affiliated with Stardock.

## Features (v0.3)

| Feature | How to use it |
|---|---|
| **Fences** | Tray icon → *New fence*. Drag the title bar to move it and drag the edges to resize. Right-click the title for options. |
| **Put icons in a fence** | Drag desktop icons into the fence. Files dropped from Explorer land on the desktop inside the fence too. |
| **Take icons out** | Drag them out of the fence onto the desktop. |
| **Move between fences** | Drag an icon from one fence to another. Drag within a fence to reorder. |
| **Real icons** | Fenced icons are your normal desktop icons. Open, rename, right-click (Explorer or Directory Opus menus), multi-select: it all works as usual. |
| **Folder portals** | Tray → *New folder portal…* shows a live view of any folder. Double-click the title to roll it up; hover to peek. |
| **Quick-hide** | **Ctrl + double-click** empty desktop space to hide or show all fences and icons. Tray → *Quick-hide on the desktop* switches to Shift/Alt + double-click, plain double-click, or off. When a key is required, Jardines swallows that double-click so tools like Directory Opus don't also react. |
| **Auto-sort rules** | Right-click a fence → *Auto-sort rules…* (e.g. `.pdf, .docx, folder`). New desktop items that match go straight into that fence. |
| **Appearance** | Right-click a fence → *Color* / *Background opacity*. |
| **Sorting** | Right-click a fence → *Sort icons* (name, type or date). |
| **Layout snapshots** | Tray → *Layout snapshots* saves and restores the whole layout. |
| **Multi-monitor layouts** | Fences remember their position separately for every display setup (which monitors, resolution, scaling). Plug in or remove a monitor and each fence goes back to where you left it in that setup. A setup it hasn't seen before keeps the same relative spot, or moves to the primary monitor if its monitor is gone. Tray → *Display layouts*. |
| **Start with Windows** | Tray → *Start with Windows*. |

## How it works

A standard fence never hides anything. Its icons stay ordinary desktop icons; Jardines only
**positions** them inside the fence, through Explorer's documented desktop folder view
(`IFolderView`). Each fence has two layers:

- a **backdrop** (the colored panel) drawn *behind* the icons, between them and the wallpaper;
- the **chrome** (title bar and frame) above them. Its body is see-through and click-through,
  so the mouse goes straight to the real icons.

Membership follows the icons: an icon you drop inside a fence joins it, one you drag out
leaves it. Fences grow taller automatically when their icons don't fit.

**Crash-safe:** if Jardines stops, crashes or is uninstalled, your icons are still normal,
visible desktop icons, left where they were. Nothing is hidden and no file is ever moved.
If quick-hide had the desktop icons switched off at the time, the next start switches them
back on (you can also do it by hand: desktop right-click → View → Show desktop icons).

Requirements on the desktop: **Auto arrange icons** and **Align icons to grid** must be off
(desktop right-click → View). Jardines offers to turn them off on first start, and shows a
warning in the tray menu while Auto arrange is on.

Upgrading from v0.1/v0.2 (which hid fenced files): the first start of v0.3 un-hides every
file the old version hid, and then arranges those icons into their fences.

## Build and run

Requirements: Windows 10/11 and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet build
dotnet run --project src/Jardines
```

Settings, snapshots and the error log live in `%APPDATA%\Jardines\`.
`Jardines.exe --diag` writes a read-only report of what Jardines sees on the desktop to
`%APPDATA%\Jardines\diag.txt`.

## Project layout

```
src/Jardines/
  App.xaml(.cs)              startup, single instance, wiring
  Models/AppConfig.cs        fences + settings (serialized to config.json)
  Services/
    FenceManager.cs          fences, icon membership + arrangement, rules, snapshots
    DesktopIcons.cs          reads/moves real desktop icons (IFolderView)
    BackdropHost.cs          fence backdrops on their own thread
    DisplaySetup.cs          monitor setups + per-setup fence placement
    DesktopWatcher.cs        reacts to new/renamed/deleted desktop files
    DesktopDoubleClickHook.cs  quick-hide gesture
    TrayIcon.cs              notification-area menu
    ConfigStore.cs           JSON persistence + snapshots
  Native/                    Win32 / shell interop, backdrop window
  Views/FenceWindow.xaml     the fence chrome (and portal contents)
```

See [ROADMAP.md](ROADMAP.md) for what's planned next.

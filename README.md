# Jardines

Organize your Windows desktop into **fences**: labeled, translucent areas that group your
desktop icons. Jardines is an independent, open project inspired by desktop-organizer tools
such as Stardock Fences. It is not affiliated with Stardock.

## Features (v0.2)

| Feature | How to use it |
|---|---|
| **Fences** | Tray icon → *New fence*. Drag the title bar to move it and drag the edges to resize. |
| **Put items in a fence** | Drag icons from the desktop (or any Explorer window) onto a fence. |
| **Take items out** | Drag them back to the desktop, or right-click the item → *Remove from fence*. |
| **Move between fences** | Drag an item from one fence to another. |
| **Roll up** | Double-click a fence's title. Hover over a rolled-up fence to peek inside. |
| **Folder portals** | Tray → *New folder portal…* shows a live view of any folder. |
| **Quick-hide** | Double-click empty desktop space to hide or show all fences and icons. |
| **Auto-sort rules** | Right-click a fence → *Auto-sort rules…* (e.g. `.pdf, .docx, folder`). New desktop items that match go straight into that fence. |
| **Appearance** | Right-click a fence → *Color* / *Background opacity*. |
| **Sorting** | Right-click a fence → *Sort items* (name, type or date). |
| **Layout snapshots** | Tray → *Layout snapshots* saves and restores the whole layout. |
| **Start with Windows** | Tray → *Start with Windows*. |
| **Multi-monitor layouts** | Fences remember their position separately for every display setup (which monitors, resolution, scaling). Plug in or remove a monitor and each fence goes back to where you left it in that setup. A setup it hasn't seen before keeps the same relative spot, or moves to the primary monitor if its monitor is gone. Tray → *Display layouts*. |

## How it works

- Every fence is a borderless WPF window owned by Explorer's desktop window (`Progman`). That
  keeps it above the wallpaper and below your apps, and it stays visible after Win+D.
- When a desktop item goes into a fence, Jardines sets the item's **Hidden** attribute so it isn't
  drawn twice (once by Explorer, once by the fence). Every file Jardines hides is recorded in
  the config, so it can always be restored.
- Files never move. They stay in your Desktop folder.

> **Important:** while Jardines isn't running, fenced items stay hidden on the desktop.
> Tray → **Return all items to desktop…** unhides everything. Do this before you uninstall.
> If you have *Show hidden files* turned on in Explorer, fenced items also show on the desktop.

Items on the *Public* desktop (shortcuts shared by all users) need admin rights to hide, so
they show in the fence **and** on the desktop.

## Build and run

Requirements: Windows 10/11 and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet build
dotnet run --project src/Jardines
```

Settings, snapshots and the error log live in `%APPDATA%\Jardines\`.

## Project layout

```
src/Jardines/
  App.xaml(.cs)            startup, single instance, wiring
  Models/AppConfig.cs      fences + settings (serialized to config.json)
  Services/
    FenceManager.cs        owns fences, items, rules, snapshots
    DesktopItems.cs        hides/unhides fenced desktop files (tracked)
    DisplaySetup.cs        monitor setups + per-setup fence placement
    DesktopWatcher.cs      reacts to new/renamed/deleted desktop files
    DesktopDoubleClickHook.cs  quick-hide on desktop double-click
    TrayIcon.cs            notification-area menu
    ConfigStore.cs         JSON persistence + snapshots
  Native/                  Win32 / shell interop
  Views/FenceWindow.xaml   the fence UI
```

See [ROADMAP.md](ROADMAP.md) for what's planned next.

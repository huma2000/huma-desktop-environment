# Roadmap

What Jardines can do today, and what's planned.

## Done in v0.1
- [x] Gardens on the desktop layer: move, resize, survive Win+D, recover after Explorer restarts
- [x] Drag and drop into, out of and between gardens
- [x] Folder portals with live updates, roll-up and peek on hover
- [x] Quick-hide from the desktop (gardens and desktop icons)
- [x] Auto-sort rules by file type and folder
- [x] Color and opacity for each garden
- [x] Sort by name, type and date
- [x] Layout snapshots (save and restore)
- [x] Start with Windows, single instance, tray menu

## Done in v0.2
- [x] Multi-monitor and resolution-aware layouts (positions saved per display setup)
- [x] Mixed-DPI positioning (gardens placed in physical pixels per monitor)

## Done in v0.3
- [x] Quick-hide trigger with a modifier key (Ctrl/Shift/Alt + double-click), swallowed so it doesn't clash with other desktop tools such as Directory Opus
- [x] Crash-safe gardens: real desktop icons are positioned inside gardens (nothing is hidden)
- [x] Normal shell context menu, rename and delete on grouped icons (they're ordinary desktop icons)
- [x] Reordering icons by dragging inside a garden
- [x] Gardens grow to fit their icons
- [x] Files hidden by v0.1/v0.2 are un-hidden automatically

## Done in v0.4
- [x] Multilingual interface: English and Spanish (garden / jardín), switchable from the tray
- [x] BSD 3-Clause license

## Done in v0.5
- [x] **Draw to create**: right-drag on empty desktop to draw a new garden (icons inside it join it; Esc cancels)
- [x] **Drop into portals**: files dropped on a portal are copied or moved into its folder (or into a subfolder dropped on)
- [x] Loose icons are pushed out of the way when a garden is moved, resized, grown or created over them
- [x] Lighter polling: Jardines reacts to Explorer's desktop change events and mouse releases, with a slow safety-net poll

## Done in v0.6
- [x] **Roll-up for standard gardens**, crash-safe: hidden icons are parked off screen (no file is touched) and always brought back on exit, by a watchdog process if Jardines dies, or on the next start
- [x] **Scrolling gardens** instead of growing (per garden), with the mouse wheel or a scrollbar
- [x] Hover to peek at a rolled-up standard garden

## Done in v0.7
- [x] Smooth scrolling: scrolling gardens glide between rows (rows that are only partly in view are parked, since real icons can't be clipped)
- [x] Parked and quick-hidden icons are brought back when Windows signs out or shuts down, before Explorer saves the desktop layout
- [x] Blurred ("frosted") backgrounds, drawn from the wallpaper per monitor and fit mode, for standard gardens and portals
- [x] Title font, size, weight and alignment, a title icon (any picture or file), and a hidden title that shows on hover
- [x] Portals: icon size, label options (show/hide, 1–3 lines), list and details views; desktop icon size from the tray
- [x] Snap gardens to screen edges, to each other and to a grid while moving or resizing (Alt moves freely)
- [x] Lock a garden's position and size (a locked garden scrolls instead of growing)
- [x] Light/dark theme following Windows: "Automatic" garden color, themed menus and dialogs, text that contrasts with each garden
- [x] Per-garden icon size, labels and views for standard gardens: the "Drawn by Jardines" icon style (the real icons are parked; the Windows context menu, rename, drag in and out still work)
- [x] Settings window (tray → Settings…, or a garden's menu), as an alternative to the context menus

## Done in v0.8
- [x] Richer rules: file/folder type, extensions, name wildcards, regular expressions, size range, modified within / older than N days; rules have a priority order and can target a tab (Settings → Rules)
- [x] Tabs inside a garden: several groups of icons, one shown at a time (the others are parked); drop icons on a tab to move them there
- [x] Desktop pages: each garden lives on a page; switch with the mouse wheel or a touchpad swipe on empty desktop, shortcuts or the tray
- [x] "Peek" shortcut (Win+Alt+Space): gardens come above all windows, drawing their icons themselves; Esc, the shortcut or a click elsewhere ends it
- [x] Search across all gardens, tabs, pages and portals (Win+Alt+J): open an item, or show it in its garden
- [x] Every shortcut and mouse gesture is customizable (Settings → Shortcuts): global keys, the end-peek and search-box keys, the desktop mouse gestures (button, click or double-click, keys), the wheel, the keys held while moving or dropping, and title/tab double-click actions; with warnings for keys taken by other apps, duplicates and clashing gestures

- [x] Unit tests (xUnit, `dotnet test`): the rule engine, the config model and its migrations, config files, shortcut text

## Done in v0.8.1
- [x] Optimization and security pass: renaming a drawn icon only ever renames it (no paths), a fallback menu when Windows can't build its context menu, a thread-safe log that rolls over at 1 MB, bounded wallpaper loading for blurred backgrounds, search that lists portals in the background, shortcuts always switched back on when the settings close

## Done in v0.8.2
- [x] Second optimization and security pass (multi-agent audit, every finding verified): about a tenth of the memory when idle (working set ~20 MB instead of ~166 MB; no WinForms; watchdog without WPF; bounded, right-sized icon cache; wallpaper decoded straight to the size the blur needs; memory trimmed when idle)
- [x] Garden membership only changes on the user's own moves (not Explorer's Sort by, icon size, Auto arrange or monitor changes); Office-style saves keep files in their garden; stale entries are cleaned up; the crash-recovery flag follows where icons really are
- [x] Jardines comes back after a cancelled sign-out; no re-entrant polls; no stuck mouse-drawing state; several smaller fixes in peek, tabs, portals, search and the settings window

## Done in v0.9.0
- [x] Installer / uninstaller: a Windows Installer package (WiX) that installs for all users to Program Files, with a Start menu shortcut, the app icon, upgrades in place, and an uninstall that closes Jardines the normal way first (hidden icons come back) and removes its "Start with Windows" entry
- [x] App icon; `Jardines.exe --exit` / `--uninstall`

## Done in v0.10.0
- [x] Setup wizard on first run (and on demand): a garden per kind of desktop item, empty kinds skipped, optional rules to keep sorting. Run again (tray, Settings → General, or `Jardines.exe --setup`), it can sort only the icons left over or start over and replace the gardens (a layout snapshot is saved first)
- [x] Every right-click option is also in the settings window (title bar opacity, sorting, new page for a garden, show/hide, search, peek, snapshots, display layouts, settings folder, exit)
- [x] Title bar opacity, down to fully transparent
- [x] Fix: garden backgrounds showed fully transparent at every opacity on recent Windows builds
- [x] Starting Jardines while it runs opens its settings; the settings tabs are readable by screen readers

## Plan: feature parity with Stardock Fences

Compared against Fences 7 (November 2026), from Stardock's product page and changelog. Each release
is a minor 0.x version; nothing becomes 1.0 until the whole list is done. Where Fences and Jardines
differ on purpose (Ctrl + double-click for quick-hide so it doesn't clash with Directory Opus,
Win+Alt+Space for peek because Win+Space switches the keyboard layout), the defaults stay and the
Fences behavior is one setting away.

### v0.11: gardens are desktop elements, not windows (done in v0.11.0)
- [x] **Windows Snap never touches a garden.** Dragging a garden to a screen edge or corner must not
  snap, maximize or resize it; Win+arrow keys, Snap Layouts (hovering a maximize button), Snap
  Assist, snap groups, "Shake to minimize", Show desktop (Win+D) and "Cascade/Stack windows" must
  not move it either, nor list it as a window to snap next to. Moving or resizing happens only
  when the user does it, with Jardines' own snapping.
  - No maximize/minimize styles and no thick resize frame (WS_THICKFRAME is what Windows Snap
    keys on); the resize edges come from Jardines' own hit-testing instead
  - Jardines' own move and resize loop in place of `DragMove()` and the system sizing loop, so
    Windows' edge-snapping never starts; Alt / the free-move keys still turn Jardines' snapping off
  - Refuse system moves and resizes Jardines didn't ask for (SC_MAXIMIZE, SC_RESTORE, SC_MINIMIZE,
    moves from other threads or programs), and restore a garden if something minimized it anyway
  - Gardens stay out of Snap Assist, Task View and Alt+Tab (tool windows)
  - The title bar always stays on screen while moving (not above the top, not under the taskbar)
  - Tested with real mouse drags to edges and corners, edge resizing, Esc to cancel, and other
    programs trying to move, maximize and minimize a garden
- [x] Fix: Jardines' own snapping didn't snap a garden being moved unless both its edges were near
  something (since v0.7)
- [x] **Merge gardens into tabs by dragging:** drop one garden on another's title bar to make it a tab
  there (its icons, color and title come along); drag a tab out onto empty desktop to make it a
  garden again (or onto another garden's title bar to move it there); "Make it a garden" in the
  tab's menu and in Settings
- [x] **Copy and paste a garden's style** (color, opacity, blur, title options, icon size, labels)
  onto other gardens, from the garden menu and Settings
- [x] **Per-tab colors** (tab menu and Settings)

### v0.12: folder portals like Explorer (done in v0.12.0)
- [x] **Browse inside a portal:** double-click a folder to open it in place; the title shows where
  you are ("Portal › … › Folder"), with Back and Up buttons (and the mouse's Back button); Back,
  Up and "Back to the portal's folder" in the menu; an option to go back to the portal's folder
  when the mouse leaves; an option to open folders in File Explorer instead; "Open in File
  Explorer" on folders; a portal only browses its own folder tree, and moves up by itself if the
  folder shown is deleted
- [x] **Search a portal:** a search button in the title bar opens a box that filters what the portal
  shows as you type (every word, any order); Enter opens the first match, Esc clears it. The
  portal takes the keyboard only while the box is in use, then gives it back to the app that had it
- [x] Portals remember each folder's view (icons, list, details), icon size and column widths
- [x] ~~Hide the folder icon in a portal's title bar~~: not needed, Jardines portals don't show one
  unless you choose a title icon

### v0.13: looks and privacy (done in v0.13.0)
- [x] **Icon tint:** tint desktop icons one color (eight colors, any color picked from the screen
  with an eyedropper, or the wallpaper's main color), with a strength, for all icons, only icons in
  gardens, or only loose icons. Drawn icons are recolored; real Explorer icons get a recolored copy
  painted exactly over them by a click-through "icon veil" window
- [x] **Fade until hovered** (Fences' Chameleon): per garden, its icons or the whole garden blend
  into the wallpaper and come back when the mouse is over the garden; loose icons too (each one
  comes back when the mouse is over it)
- [x] **Privacy:** per garden, hide icon names and/or blur the title until hovered; hide the names
  of loose icons; optionally show everything while the desktop is in use (has the focus)
- [x] **Corner style:** square, slightly rounded, rounded, very or extra rounded; **Mica** material
  (the wallpaper melted into soft, half-saturated color) with the garden opacity as its strength
- [x] Hide shortcut arrows and sync badges on icons in gardens: drawn icons never had them; real
  icons can be covered with a clean copy (Settings → General)

### v0.14: organization extras (done in v0.14.0)
- [x] **Rules on shortcut targets:** match `.lnk`, `.url` and `.website` files by what they point to
  (e.g. every Steam game), and exact-name rules
- [x] **Sort by times opened** (counted by Jardines when items are opened from gardens, peek or search)
- [x] **Auto roll-up when docked:** a garden snapped to a screen edge rolls up until hovered
- [x] **Quick-hide options:** leave loose icons visible; hide icons whenever the desktop isn't in use
- [x] **Swap screens:** move every garden and loose icon from one monitor to another (or swap two)
- [x] **Desktop icon spacing**, and Ctrl + mouse wheel over the desktop or a garden to change icon size
- [x] **Peek button** in the tray menu and as an optional taskbar button

### v0.15: safety net and reach (done in v0.15.0)
- [x] **Automatic backups** of the settings (kept for a few days, restorable from Settings)


### Not planned
- Fences for Business (central deployment, locked layouts, license management) and touch "flick"
  gestures

## Robustness
- [ ] More languages (see v0.15)
- [ ] **More languages** (Fences has 11: Dutch, French, German, Korean, Polish, Portuguese,
  Russian, Simplified and Traditional Chinese besides English and Spanish)
- [ ] **ARM64 build** and installer
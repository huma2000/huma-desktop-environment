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


### v0.16: Fences finishing touches (done in v0.16.0)
Compared again against Fences 7 (December 2026): the smaller options Fences has and Jardines didn't.
- [x] **Quick-hide exceptions:** items that stay visible when everything is hidden, by extension or
  name pattern (e.g. `*.website`, `Recycle Bin`), in Settings → *General* → *Quick-hide and peek*
  - With no exceptions, quick-hide keeps hiding Explorer's icon view as before (instant)
  - With exceptions, it parks every other loose icon instead and puts each back on its own spot
    afterwards (also after a crash, through the watchdog); exceptions inside a garden stay where
    they are, without the garden
- [x] **"Always put files like this in a garden…"**: makes a rule at the top of the list that sends
  items with that extension (or that shortcut target, or that exact name) to the chosen garden, and
  can sort the matching items already on the desktop
  - Drawn gardens: in the item's right-click menu
  - Real desktop icons: a classic shell verb (`HKCU\Software\Classes\*\shell`, limited to the
    desktop folders with `AppliesTo`) that runs `Jardines.exe --rule "<path>"`; the running Jardines
    opens the dialog
  - Not yet in portals, peek and search
- [x] **"Configure Jardines" in the desktop right-click menu:** a `DesktopBackground` shell verb that
  opens the settings. Both entries are under *Show more options* on Windows 11 (the modern menu needs
  a signed sparse package with an `IExplorerCommand`, so that part waits for code signing); they can
  be turned off in Settings → *General*, and are removed on uninstall
- [x] **Single click opens a rolled-up garden** (Settings → *Shortcuts*), next to the hover option
- [x] **Scrollbars that hide when not in use:** the scrollbar of a scrolling garden or portal shows
  only while the mouse is over it (an option, on by default)
- [x] **Peek background:** none (as before), dimmed or blurred (Settings → *General*)
- [x] **Tab styles** per garden: flat, segmented, rounded (pills), or a menu only (the active tab's
  name with a ▾ that lists the others, for narrow gardens); copied with *Copy style*
- [x] **Create a debug package** (Settings → *General* and the tray menu): a zip on the desktop with
  the log, the settings, `--diag` output, the display setup and the version. Nothing is uploaded
- [x] Fixed on the way: while peeking, only one garden stayed above the other windows; shell items
  such as the Recycle Bin were found by their ID instead of their name (search, drawn gardens)

### v0.17: seeing files (done in v0.17.0)
Ideas from other desktop organizers (Nimi Places, iTop Easy Desktop, SpringDesk) that Fences doesn't have.
- [x] **Thumbnails** of pictures, videos, PDFs and documents in drawn gardens and portals, as
  Explorer shows them on the desktop
  - `IShellItemImageFactory.GetImage` (thumbnails only, never a stretched icon) on a worker thread
    of its own, at icon sizes of 48 and up, for the first 500 items; a bounded cache (300) keyed by
    path, size and modified time
  - A per-garden option (*Appearance* → *Thumbnails*), on by default and copied with *Copy style*;
    the file-type icon shows until the thumbnail is ready, and stays if there is none (e.g. a PDF
    when no PDF thumbnail handler is installed)
- [x] **Quick look:** the quick look key (Space by default, Settings → *Shortcuts*) on a selected
  item opens a preview; arrow keys go to the next or previous item; Space or Esc closes it
  - Works in drawn gardens, portals, peek, real desktop icons and from the item menus (*Quick look*);
    in the search window it is Ctrl+Space (Space types a space there)
  - Pictures with WPF's decoders (at their real size at most, turned by their EXIF orientation),
    video and audio with `MediaElement`, fonts drawn by Jardines (Windows' font preview handler
    drew black bars), text and code as plain text (the first 256K characters), everything else
    (PDF, Office…) through the preview handlers installed in Windows (`IPreviewHandler`), the same
    ones File Explorer's preview pane uses; with none, a large icon or thumbnail and the details
  - Real desktop icons: a low-level keyboard hook that only acts while the desktop is in front and
    no icon is being renamed; the selection comes from Explorer's folder view
    (`IFolderView2.GetSelectedItem`), in the desktop's reading order for the arrow keys
  - The preview window opens on the screen of the item; closing it gives the keyboard back to the
    desktop, the garden or the search box
  - Audio and video play without controls for now
- [x] **Type on the desktop to search** (off by default, since Explorer's own type-to-select is
  useful too, Settings → *Shortcuts*): with the desktop in front, the first letter or digit typed
  opens the search window with it, in the keyboard layout in use
- [x] **More ways to sort:** size, date created, extension; and *Reverse order* for every sort
  (garden menu and Settings → *Gardens*)
- [x] Fixed on the way: a click on the desktop by another program (e.g. automation tools) didn't
  end a selection made in a garden

### v0.18: PowerToys Command Palette and Peek (done in v0.18.0)
Jardines' own search and quick look stay the default and keep working without PowerToys. With
PowerToys installed, its Command Palette can be the search (through a Jardines extension) and its Peek
can be the quick look. PowerToys is found through its install folder and its own settings files
(`%LOCALAPPDATA%\Microsoft\PowerToys\settings.json` says which of its tools are turned on; Peek's and
the palette's settings give their shortcuts); Jardines reads these and never changes PowerToys' settings.
- [x] **Search and quick look** in Settings → *General*, and as a page of its own in the setup wizard
  (step 3): what PowerToys has, the two choices, the extension and *Install PowerToys…*. Checked again
  whenever the panel is shown, so installing PowerToys meanwhile is picked up
- [x] **Choosing the search:** *Jardines search* or *Command Palette*
  - The second choice is offered only when the Command Palette is installed (its
    `Microsoft.CommandPalette` package is found for this user); if it or the extension is removed
    later, Jardines uses its own search and says so once
  - With the Command Palette chosen, the search shortcut (Win+Alt+J), the tray's *Search gardens…*
    and typing on the desktop open the palette right on the Jardines page, with the typed text, through
    an `x-cmdpal://commands/<extension>/<command>?query=…` link. The palette asks once whether to
    allow the link (*Open once* or *Always allow*)
  - When the palette's own shortcut is the same as Jardines' peek shortcut, the panel warns and offers
    to change Jardines' shortcuts
- [x] **The Jardines extension for the Command Palette** (`src/Jardines.CommandPalette`): a small
  program of its own, compiled to native code (Native AOT, one 5.4 MB exe that needs no .NET), with
  the Command Palette SDK and the COM server of Microsoft's extension template (Shmuelie.WinRTServer)
  - The palette only finds extensions in Windows' package catalog
    (`AppExtensionCatalog.Open("com.microsoft.commandpalette")`); registry-only extensions aren't read
    yet (PowerToys issue #44901), so the build lays out a package (`AppxManifest.xml` and logos) next
    to the program, in `CommandPalette\` beside Jardines.exe
  - A *Search your gardens* page whose results update as you type, with thumbnails, plus a fallback
    result (*Found in your gardens for "…"*) in the palette's main list
  - Results come from the running Jardines over a named pipe for this user only
    (`Jardines.Search.<SID>`, one JSON line each way), so they are the same as Jardines' own search
    (gardens, tabs, pages, portals); the texts come from Jardines too, in its language. When Jardines
    isn't running, the page says so and offers to start it
  - Commands on a result: *Open* (counts as opened), *Show in its garden* (Ctrl+Enter), *Quick look*
    (Jardines' or Peek, as chosen, through the results), *Open file location*, *Copy path*
- [x] **Installing it from Jardines:** *Install the Jardines extension* registers the package for this
  user (Windows PowerShell's `Add-AppxPackage`, no admin) and makes the palette the search; *Remove*
  takes it away and goes back to Jardines' search; the uninstaller removes it too, and the installer
  stops it before replacing its files. (After replacing the files of an installed extension by hand
  while developing, `x-cmdpal://reload` makes the palette load them again)
- [x] **Installing PowerToys from Jardines:** when it is missing, *Install PowerToys…* runs
  `winget install --id Microsoft.PowerToys --exact` in a visible window (or opens its Microsoft Store
  page if winget isn't there), and the panel updates when it is done
- [x] **Quick look with PowerToys Peek:** *Jardines quick look* or *PowerToys Peek*, offered when Peek
  is installed and turned on in PowerToys
  - Drawn gardens, portals, peek and search results: Jardines starts `PowerToys.Peek.UI.exe` with the
    garden's items, the selected one first and the rest after it in order, so Peek's arrow keys go
    through the garden as Jardines' own quick look does (tested with PowerToys 0.102.3290; versions
    before 0.102.2933 take one file only, so only the selected item is passed)
  - Real desktop icons: Peek already previews the desktop's selection with its own shortcut, and with
    Space if its *Space to activate* option is on; Jardines lets those keys through to Peek instead of
    taking them (unless an item of a garden is selected)
  - Things Peek can't show (the Recycle Bin, This PC and other shell items without a file) and any
    failure to start Peek open Jardines' quick look instead
  - Peek's Ctrl+Space doesn't take the key from Jardines' search window (Peek only reacts while File
    Explorer or the desktop is in front), so no warning is needed for it
- [x] v0.18.1, a security and speed pass: the extension only talks to a pipe this user owns, and
  never lets it act as the user (pipe names are shared by every user on the PC); paths reach the
  PowerShell commands through the environment, never inside the command's text; the desktop keyboard
  hook no longer reads PowerToys' files (they are read in the background); the search server waits
  longer after each failure in a row
- Signing moved to the v1.0 release (below)

### v0.19: placing and marking (done in v0.19.0)
- [x] **Exact position and size:** screen, left, top, width and height (in pixels from the top-left
  of the screen's usable area) in Settings → *Gardens* → *Position and size*. Applied on Enter or
  when the box loses focus (not on every keystroke, so typing "1200" doesn't move the garden to 1,
  12 and 120 on the way); kept per display setup like a drag would be, held on the screen and no
  smaller than a garden can be, and the boxes show where it really went
- [x] **A picture as a garden's background:** Settings → *Gardens* → *Picture*, with fill, fit, tile
  or center, and the garden opacity as its strength; it takes the place of the blur or Mica
  - The picture is copied into the settings folder (`pictures\`, named from its content, so the
    same picture is kept once) and moving or deleting the original doesn't break it
  - Pictures no setting, snapshot or backup uses any more are removed at start-up
  - Real-icon gardens paint it in their backdrop (GDI+ on the backdrop thread, scaled down to
    at most 3840 px once); drawn gardens and portals paint it in WPF; copied with a garden's style
- [x] **Colored labels on items** (red, orange, yellow, green, blue, purple, gray)
  - Set from an item's menu in a garden (*Label* submenu), from Windows' own menu on desktop items
    (*Label*, under *Show more options* on Windows 11; once per selected item, handed to the
    running Jardines as request files), or by a rule (*Then label it*)
  - Drawn gardens and portals draw the label behind the item; for real desktop icons the garden's
    backdrop draws it under the icon's cell (the garden is behind the icons); loose icons can't
    have one
  - Sort by label (in menu order, unlabeled last); search (Jardines' and the Command Palette's)
    finds items by their label's name, in the interface language or in English, after name matches
  - Labels follow renamed items
- [x] **Gardens that show only sometimes:** Settings → *Gardens* → *When it shows*: only on some
  virtual desktops, and/or only on some days between two times
  - The current virtual desktop comes from Explorer's `VirtualDesktops\CurrentVirtualDesktop`
    registry value (or Windows 10's per-session one), watched with `RegNotifyChangeKeyValue` on
    that key only (no polling); desktops are listed by name; a removed desktop shows its gardens
    everywhere rather than losing them
  - Hours past midnight (22:00–2:00) belong to the day they start; checked on the minute
  - A garden that shouldn't show is put away like a garden on another page (its icons are parked)
- [x] **A "New on the desktop" garden:** new items land there first and leave after 1 to 30 days,
  going where the rules send them, or back onto the desktop
  - One per page at most; aged items leave at start-up and then hourly, never while icons are
    being dragged
  - Set from the garden menu (*New items land here*), Settings → *Gardens*, or the setup wizard
    (*Also a "New on the desktop" garden*)

### v1.0: release
- [ ] **Code signing:** not decided yet. Until then the Command Palette extension is unsigned and is
  installed with Windows developer mode on (`Add-AppxPackage -Register`); without developer mode the
  panel says so and doesn't offer it. A signed `Jardines.CommandPalette.msix` next to the program is
  used instead when there is one. Signing also covers Jardines.exe and the installer (no SmartScreen
  warning), and allows the Windows 11 right-click menu entries from v0.16 (a signed sparse package
  with an `IExplorerCommand`). Options: Azure Artifact Signing or the Microsoft Store

### Not planned
- Fences for Business (central deployment, locked layouts, license management) and touch "flick"
  gestures
- From other organizers: wallpapers, widgets, AI chat and taskbar themes (iTop Easy Desktop), a
  whole-disk index and timeline (Deskora), a drag basket summoned by shaking the mouse (Tokri), and
  password-locked boxes (they would need real file encryption to be honest about privacy)

## Robustness
- [ ] More languages (see v0.15)
- [ ] **More languages** (Fences has 11: Dutch, French, German, Korean, Polish, Portuguese,
  Russian, Simplified and Traditional Chinese besides English and Spanish)
- [ ] **ARM64 build** and installer
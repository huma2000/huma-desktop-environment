# Roadmap

What HDE can do today, and what's planned.
(The Gardens module took this name after 0.36.1. The rename is complete: settings, shortcuts and the Command Palette extension of 0.36.1 and older aren't carried over.)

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
- [x] Lighter polling: Gardens reacts to Explorer's desktop change events and mouse releases, with a slow safety-net poll

## Done in v0.6
- [x] **Roll-up for standard gardens**, crash-safe: hidden icons are parked off screen (no file is touched) and always brought back on exit, by a watchdog process if Gardens dies, or on the next start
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
- [x] Per-garden icon size, labels and views for standard gardens: the "Drawn by Gardens" icon style (the real icons are parked; the Windows context menu, rename, drag in and out still work)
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
- [x] Gardens comes back after a cancelled sign-out; no re-entrant polls; no stuck mouse-drawing state; several smaller fixes in peek, tabs, portals, search and the settings window

## Done in v0.9.0
- [x] Installer / uninstaller: a Windows Installer package (WiX) that installs for all users to Program Files, with a Start menu shortcut, the app icon, upgrades in place, and an uninstall that closes Gardens the normal way first (hidden icons come back) and removes its "Start with Windows" entry
- [x] App icon; `Huma.exe --exit` / `--uninstall`

## Done in v0.10.0
- [x] **HDE's welcome** at the very first start: what HDE is, which parts to use (HDE restarts if
  that changes), each module's questions (the first dock's place and the taskbar, the gardens and
  the search), start with Windows (`WelcomeWindow.cs`, `IHumaModule.Welcome`)
- [x] Setup wizard on first run (and on demand): a garden per kind of desktop item, empty kinds skipped, optional rules to keep sorting. Run again (tray, Settings → General, or `Huma.exe --setup`), it can sort only the icons left over or start over and replace the gardens (a layout snapshot is saved first)
- [x] Every right-click option is also in the settings window (title bar opacity, sorting, new page for a garden, show/hide, search, peek, snapshots, display layouts, settings folder, exit)
- [x] Title bar opacity, down to fully transparent
- [x] Fix: garden backgrounds showed fully transparent at every opacity on recent Windows builds
- [x] Starting Gardens while it runs opens its settings; the settings tabs are readable by screen readers

## Plan: feature parity with Stardock Fences

Compared against Fences 7 (November 2026), from Stardock's product page and changelog. Each release
is a minor 0.x version; nothing becomes 1.0 until the whole list is done. Where Fences and Gardens
differ on purpose (Ctrl + double-click for quick-hide so it doesn't clash with Directory Opus,
Win+Alt+Space for peek because Win+Space switches the keyboard layout), the defaults stay and the
Fences behavior is one setting away.

### v0.11: gardens are desktop elements, not windows (done in v0.11.0)
- [x] **Windows Snap never touches a garden.** Dragging a garden to a screen edge or corner must not
  snap, maximize or resize it; Win+arrow keys, Snap Layouts (hovering a maximize button), Snap
  Assist, snap groups, "Shake to minimize", Show desktop (Win+D) and "Cascade/Stack windows" must
  not move it either, nor list it as a window to snap next to. Moving or resizing happens only
  when the user does it, with Gardens' own snapping.
  - No maximize/minimize styles and no thick resize frame (WS_THICKFRAME is what Windows Snap
    keys on); the resize edges come from Gardens' own hit-testing instead
  - Gardens' own move and resize loop in place of `DragMove()` and the system sizing loop, so
    Windows' edge-snapping never starts; Alt / the free-move keys still turn Gardens' snapping off
  - Refuse system moves and resizes Gardens didn't ask for (SC_MAXIMIZE, SC_RESTORE, SC_MINIMIZE,
    moves from other threads or programs), and restore a garden if something minimized it anyway
  - Gardens stay out of Snap Assist, Task View and Alt+Tab (tool windows)
  - The title bar always stays on screen while moving (not above the top, not under the taskbar)
  - Tested with real mouse drags to edges and corners, edge resizing, Esc to cancel, and other
    programs trying to move, maximize and minimize a garden
- [x] Fix: Gardens' own snapping didn't snap a garden being moved unless both its edges were near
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
- [x] ~~Hide the folder icon in a portal's title bar~~: not needed, Gardens portals don't show one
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
- [x] **Sort by times opened** (counted by Gardens when items are opened from gardens, peek or search)
- [x] **Auto roll-up when docked:** a garden snapped to a screen edge rolls up until hovered
- [x] **Quick-hide options:** leave loose icons visible; hide icons whenever the desktop isn't in use
- [x] **Swap screens:** move every garden and loose icon from one monitor to another (or swap two)
- [x] **Desktop icon spacing**, and Ctrl + mouse wheel over the desktop or a garden to change icon size
- [x] **Peek button** in the tray menu and as an optional taskbar button

### v0.15: safety net and reach (done in v0.15.0)
- [x] **Automatic backups** of the settings (kept for a few days, restorable from Settings)


### v0.16: Fences finishing touches (done in v0.16.0)
Compared again against Fences 7 (December 2026): the smaller options Fences has and Gardens didn't.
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
    desktop folders with `AppliesTo`) that runs `Huma.exe --rule "<path>"`; the running Gardens
    opens the dialog
  - Not yet in portals, peek and search
- [x] **"Configure Gardens" in the desktop right-click menu:** a `DesktopBackground` shell verb that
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
    video and audio with `MediaElement`, fonts drawn by Gardens (Windows' font preview handler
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
Gardens' own search and quick look stay the default and keep working without PowerToys. With
PowerToys installed, its Command Palette can be the search (through a Gardens extension) and its Peek
can be the quick look. PowerToys is found through its install folder and its own settings files
(`%LOCALAPPDATA%\Microsoft\PowerToys\settings.json` says which of its tools are turned on; Peek's and
the palette's settings give their shortcuts); Gardens reads these and never changes PowerToys' settings.
- [x] **Search and quick look** in Settings → *General*, and as a page of its own in the setup wizard
  (step 3): what PowerToys has, the two choices, the extension and *Install PowerToys…*. Checked again
  whenever the panel is shown, so installing PowerToys meanwhile is picked up
- [x] **Choosing the search:** *Gardens search* or *Command Palette*
  - The second choice is offered only when the Command Palette is installed (its
    `Microsoft.CommandPalette` package is found for this user); if it or the extension is removed
    later, Gardens uses its own search and says so once
  - With the Command Palette chosen, the search shortcut (Win+Alt+J), the tray's *Search gardens…*
    and typing on the desktop open the palette right on the Gardens page, with the typed text, through
    an `x-cmdpal://commands/<extension>/<command>?query=…` link. The palette asks once whether to
    allow the link (*Open once* or *Always allow*)
  - When the palette's own shortcut is the same as Gardens' peek shortcut, the panel warns and offers
    to change Gardens' shortcuts
- [x] **The Gardens extension for the Command Palette** (`src/Huma.CommandPalette`): a small
  program of its own, compiled to native code (Native AOT, one 5.4 MB exe that needs no .NET), with
  the Command Palette SDK and the COM server of Microsoft's extension template (Shmuelie.WinRTServer)
  - The palette only finds extensions in Windows' package catalog
    (`AppExtensionCatalog.Open("com.microsoft.commandpalette")`); registry-only extensions aren't read
    yet (PowerToys issue #44901), so the build lays out a package (`AppxManifest.xml` and logos) next
    to the program, in `CommandPalette\` beside Huma.exe
  - A *Search your gardens* page whose results update as you type, with thumbnails, plus a fallback
    result (*Found in your gardens for "…"*) in the palette's main list
  - Results come from the running Gardens over a named pipe for this user only
    (`Gardens.Search.<SID>`, one JSON line each way), so they are the same as Gardens' own search
    (gardens, tabs, pages, portals); the texts come from Gardens too, in its language. When Gardens
    isn't running, the page says so and offers to start it
  - Commands on a result: *Open* (counts as opened), *Show in its garden* (Ctrl+Enter), *Quick look*
    (Gardens' or Peek, as chosen, through the results), *Open file location*, *Copy path*
- [x] **Installing it from Gardens:** *Install the Gardens extension* registers the package for this
  user (Windows PowerShell's `Add-AppxPackage`, no admin) and makes the palette the search; *Remove*
  takes it away and goes back to Gardens' search; the uninstaller removes it too, and the installer
  stops it before replacing its files. (After replacing the files of an installed extension by hand
  while developing, `x-cmdpal://reload` makes the palette load them again)
- [x] **Installing PowerToys from Gardens:** when it is missing, *Install PowerToys…* runs
  `winget install --id Microsoft.PowerToys --exact` in a visible window (or opens its Microsoft Store
  page if winget isn't there), and the panel updates when it is done
- [x] **Quick look with PowerToys Peek:** *Gardens quick look* or *PowerToys Peek*, offered when Peek
  is installed and turned on in PowerToys
  - Drawn gardens, portals, peek and search results: Gardens starts `PowerToys.Peek.UI.exe` with the
    garden's items, the selected one first and the rest after it in order, so Peek's arrow keys go
    through the garden as Gardens' own quick look does (tested with PowerToys 0.102.3290; versions
    before 0.102.2933 take one file only, so only the selected item is passed)
  - Real desktop icons: Peek already previews the desktop's selection with its own shortcut, and with
    Space if its *Space to activate* option is on; Gardens lets those keys through to Peek instead of
    taking them (unless an item of a garden is selected)
  - Things Peek can't show (the Recycle Bin, This PC and other shell items without a file) and any
    failure to start Peek open Gardens' quick look instead
  - Peek's Ctrl+Space doesn't take the key from Gardens' search window (Peek only reacts while File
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
    running Gardens as request files), or by a rule (*Then label it*)
  - Drawn gardens and portals draw the label behind the item; for real desktop icons the garden's
    backdrop draws it under the icon's cell (the garden is behind the icons); loose icons can't
    have one
  - Sort by label (in menu order, unlabeled last); search (Gardens' and the Command Palette's)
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

## Plan: HUMA Desktop Environment (preliminary)

The gardens program grows into **HUMA Desktop Environment**: a set of desktop modules for Windows, with gardens
as one module among docks and taskbars, the notification area, widgets, a radial menu,
a Start menu and PowerToys' Command Palette. It relies on Explorer as little as possible, and replacing
Explorer may be explored later. This is a first outline to agree on scope and order, not a
commitment. Versions stay 0.x until all of it is done, so v1.0 moves to the end of this plan.

Ideas come from docks (ObjectDock, RocketDock), the Windows taskbar and radial launchers
(RadialDeck, Radial Menu, Splat). HDE makes its own design, names and look; it doesn't copy theirs.

### Principles
- **Memory first:** each module has a memory budget, measured in every release (working set and
  private bytes, idle and in use), next to the overall budget. A module that is turned off isn't
  loaded at all. Prefer event-driven work (WinEvent hooks, shell hook messages, registry and file
  notifications) to polling. Share one icon cache, one window tracker and one timer. Let go of what
  isn't on screen (as `MemoryTrim` and the picture cache already do)
- **One process, separate modules:** one host process shares the .NET runtime and WPF, which is
  where most of the memory goes. A second process would roughly double that, so only a part that
  could take the rest down (the tray host, maybe) gets one, and only if a test shows it needs it.
  Each module is its own assembly against a small contract: start, stop, its settings pages, its
  settings section, the actions it offers
- **One settings window:** sections for each module (plus General, Shortcuts, Backups), each
  module turned on or off there. One theme, one language, one shortcut registry (with the
  conflict checks the Shortcuts tab already has), one backup of everything
- **Shared building blocks before features:** docks, the radial menu, widgets and the palette all
  launch things, so they share one **action** model (open a program, file, folder or address;
  send keys; run a command or script; a system action such as lock, sleep or volume; a module
  action such as peek, show a garden or switch page; a Command Palette command)
- **As little Explorer as possible:** "Explorer" here means the `explorer.exe` process (the
  taskbar, Start, the desktop's icons, the tray). Windows' shell libraries (`shell32`: icons, file
  menus, file operations, thumbnails) work without it and stay in use. Every new module works the
  same whether `explorer.exe` runs or not, and each release says what still needs it. While
  Explorer runs, whatever of it HDE hides always comes back when HDE closes or crashes (the
  watchdog already does this for icons)

### Order, and why
1. **The module host** comes first: everything else plugs into it.
2. **Docks**, then **docks as taskbars**, the **notification area** and the **system widgets**
   (clock, volume, network, battery): together they cover everything the Windows taskbar does, so
   it can be hidden (v0.25). That is the biggest step away from Explorer, and the dock builds the
   action model and window tracker the later modules use.
3. **HDE's own Start menu** next (v0.26): with the taskbar replaced, Windows' Start is the part of
   Explorer people still open all day, and the docks' start button opens it until then. It uses
   HDE's own search; the Command Palette's results join later. It comes before the study of
   running without Explorer, because Windows' Start needs Explorer.
4. **More widgets** next (v0.27): the docks, gardens and desktop already host widgets, so new
   ones are useful at once.
5. **The radial menu** (v0.28), a small module once actions exist, and **the Command Palette
   everywhere** (v0.29, done), which ties the modules together.
6. **Window groups** (v0.30): windows of any programs as tabs of one window, like Stardock's
   Groupy 2. It builds on the experimental tabs on other programs' windows (the Haiku theme) and the
   window tracker, and is a module of its own, so it can be left off. Moved ahead of the desktop
   and the study below.
7. **HDE's own desktop** (v0.31), so gardens no longer move Explorer's icons, and then a study of
   running **without Explorer at all** (v0.32).
8. **What similar programs have** (v0.33, from a feature check against them): HDE's desktop by
   keyboard and box selection first, then jump-list tasks, windows run as administrator, updates,
   a Win+X menu, and the radial menu with a pen, touch or gamepad.

### v0.20: the module host, no new features (done in v0.20.0; the open items move on)
- [x] Measure the memory baseline (Release, self-contained, two monitors, 2026-12-08). Versions
  0.19 and 0.20 measure the same, so the split into a host and modules costs nothing:

  | | 0.19 | 0.20 |
  |---|---|---|
  | Working set 8 s after start | 170.9 MB | 170.8 MB |
  | Working set idle (after the trim at 20 s) | 18.5 MB | 18.4 MB |
  | Working set idle, 2 minutes in | 22.7 MB | 23.0 MB |
  | Private memory, idle | 101.2 MB | 100.9 MB |
  | Peak working set | 175.3 MB | 174.9 MB |
  | Threads / handles, idle | 22 / 2074 | 22 / 2076 |
  | Watchdog: working set / private | 4.9 / 8.1 MB | 5.1 / 8.3 MB |

  Most of the private memory is WPF and the .NET runtime, set aside at start and paged out by the
  trim. That's the cost every module after Gardens shares rather than adds to
- [x] The same measured busy, to compare each new module against (2026-12-10, after v0.29: Release,
  self-contained, every module on, two monitors, no docks; a portal of `C:\Windows` on the desktop;
  the mean of two runs). Busy is the gardens' settings page and their search window open; "closed"
  is 8 s after closing them, before the next trim:

  | | Working set | Private | Threads / handles |
  |---|---|---|---|
  | 6 s after start | 196 MB | 112 MB | 35 / 2330 |
  | Idle, after the trim at 20 s | 14 MB | 118 MB | 29 / 2310 |
  | Busy | 145 MB | 158 MB | 33 / 2640 |
  | Closed again | 24 MB | 142 MB | 31 / 2610 |
  | Peak working set | 203 MB | | |

  Against 0.20's 171 MB at start and 101 MB private idle, the five modules (and v0.21–v0.29's
  features) add about 25 MB at start and 17 MB private idle; the idle working set stays small.
  Not measured on one screen: that means changing the PC's display setup
- [x] Rename to HUMA Desktop Environment: program, installer (`HUMA-<version>-x64.msi`, Program
  Files\HUMA), Start menu entry, settings folder (`%APPDATA%\HUMA`), "start with Windows",
  the registry key and the names the running program listens on. The solution is `Huma.sln`; the
  Gardens module lives in `src/Modules/Gardens`
- [x] Split the solution into **Core** (host, settings, config, theme, language, hooks, hotkeys,
  logging, watchdog, backups) and **Gardens** (everything gardens do today)
  - [x] `src/Core/Huma.Core`: text lookup across modules' strings, the log, monitors, virtual
    desktops, memory trimming, launching, start with Windows, Win32 calls
  - [x] `src/Huma`: the program (`Huma.exe`) loads the modules, keeps one copy running, closes
    them for the installer; Gardens is a library module (`IHumaModule`). "Start with Windows" follows the
    new program
  - [x] Out of Gardens: the settings (one window, v0.20), the theme (v0.25), global hotkeys
    (`GlobalHotkey`) and the tray icon (`HumaTray`: one HDE icon whose menu has each module's part,
    then HDE's settings, start with Windows and exit; Gardens adds its gardens' part and its
    double-click). Gestures and the watchdogs stay in their modules: each recovers only what its
    module changed (Gardens the desktop's icons, Docks the Windows taskbar)
- [x] Module contract and loading (only enabled modules load), with per-module settings sections in
  the config file
  - [x] The contract and loading by reflection (a module that isn't loaded costs nothing)
  - [x] Turning modules on and off (Settings → HDE; applied on restart, with a *Restart HDE*
    button); a module that is off isn't loaded. Each module keeps its own settings file; HDE's
    is `huma.json`
- [x] Central settings window: a navigation list with General, then one section per module, then
  Shortcuts and Backups; the Gardens tabs move in as they are
  - [x] One window, a page per module (Gardens' General, Shortcuts, Gardens and Rules tabs, as
    they were) and HDE's own page; every "Settings…" in Gardens opens it on its page
  - [x] General, Shortcuts and Backups as HDE-wide pages (once a second module needs them)
    - [x] General is HDE's own page (modules on and off, the Command Palette, the settings file)
    - [x] Shortcuts: every module's shortcuts that work everywhere (`HumaShortcuts`: Gardens', Start's,
      the radial menu's), edited in one list; the same keys in two modules, or keys another program
      has, are pointed out there and on the module's own page
    - [x] Backups: every setting backed up once a day when something changed (a `.humasettings` in
      `%APPDATA%\HUMA\Backups`, the newest 10 kept), listed and loaded back on HDE's page (how
      things are now is backed up first); Gardens keeps its own daily copies of its config too
- [x] Shared services in the core: the icon cache and thumbnails (from Gardens), a window tracker
  (the windows a taskbar lists, on every virtual desktop, with their app, monitor, desktop and
  minimized state, from WinEvent hooks, nothing polled) and the action model (open, run, press keys,
  or a module's command; Gardens offers its seven shortcut actions as commands). The action
  editor comes with the docks (v0.21), the first place that edits actions
- [x] An inventory of what needs `explorer.exe` today ([docs/explorer-inventory.md](docs/explorer-inventory.md)),
  and a test mode that runs HDE with Explorer stopped, to see what breaks (`tools/without-explorer.ps1`)
- [x] **Spikes**, to find out early what Windows allows: receiving tray icons while Explorer's
  taskbar runs and when it doesn't (v0.23), an app bar beside the Windows taskbar, hiding the Windows
  taskbar cleanly on Windows 11, and a no-activate radial menu that still sends keys to the window
  underneath. All four are written ([tools/spikes](tools/spikes/README.md))
  - [x] A no-activate menu leaves the window in front in front (checked)
  - [x] Its keys reach the window underneath (checked with the real radial menu in v0.28: a keys
    slice types into the window the pointer was over)
  - [x] The app bar, hiding the taskbar, and the tray: answered by building them (docks that reserve
    space, v0.21; the notification area beside Explorer's taskbar, v0.23; the hidden taskbar, v0.25).
    The tray without Explorer at all is v0.32's

### v0.21: docks (done in v0.21.0)
- [x] Any number of docks, each on any edge of any screen, using the whole edge or only part of it
  (aligned at the start, center or end, with a length or "as long as its items"). The Docks module
  (`src/Modules/Docks`) starts with no docks: they're added in Settings → Docks. Items are dropped
  on a dock or picked from its menu; a dock never takes the focus
- [x] Either **reserve space** (an app bar: windows don't cover it, maximized windows stop at it)
  or **float** above windows, autohide, or stay below windows like a garden. A reserving dock steps
  behind full-screen programs. A hidden dock is a 3-pixel strip at its edge (shrunk, never slid onto
  the next screen); on the taskbar's edge that strip sits just above the taskbar until v0.25 hides it
- [x] **Tabs:** a dock can hold several sets of items (Apps, Games, Work…), switched from folder
  tabs on its long edge away from the screen's edge (as ObjectDock has them); each tab has its own
  color, which the dock takes while it's shown. Tabs can be dragged from one dock to another, as
  gardens' tabs already can, and renamed from their menu. Deleting a tab that holds items asks what
  to do with them: delete them with it, move them to a tab chosen, or don't delete the tab
- [x] Items: programs, files, folders (opening as a stack or grid), separators, actions. A stack
  lists the newest first, a grid opens subfolders in place; both show up to 60 items and are made
  only when opened
- [x] The action editor (core, shared with the radial menu): pick a program, file, keys or command;
  keys can be recorded
- [x] Icon zoom near the pointer (optional, 125–200%: icons grow into a clear margin that clicks
  pass through), labels, a per-dock background, opacity and corners ("Automatic" follows light and
  dark), drag items to reorder them or onto another dock, drop files on a program to open them with it
- [x] Colors for every part, as for gardens: the dock's background, its outline, its text and each
  tab's, from a palette, picked from the screen or typed; text is readable on any color by itself
- [x] Per monitor, per desktop page and per virtual desktop, like gardens: the gardens module
  publishes its pages through the core (`DesktopPages`), so docks follow them, and a deleted page's
  docks move to the page before it. A dock whose pages or desktops are gone still shows; with the
  gardens module off there are no pages and every dock shows. A dock that's put away gives back the
  space it reserved
- [x] A start button that opens Windows' Start for now (HDE's own Start menu comes in v0.26): an
  item of its own (right-click a dock → *Add a start button*), pressing the Windows key

### v0.22: docks as taskbars (done in v0.22.0)
- [x] Running windows in a dock: filtered like a taskbar (visible, unowned, not tool windows, not
  cloaked, not store apps' inner windows), grouped by app (AppUserModelID, or the program), with
  the app's icon as the taskbar shows it (the registered app's, else the window's own, else the
  program's); click to bring forward, cycle through an app's windows, or minimize; a menu of its
  windows and closing them; only this screen's or this virtual desktop's windows, or all of them
- [x] Pinned and running together: a pinned program, shortcut or store app shows its open windows
  (matched by the app ID a shortcut or store app gives them, else by program file) and clicking it
  brings them forward instead of starting another; its windows aren't shown twice; drag an open app
  onto the dock (or right-click → *Pin to the dock*) to pin it
- [x] Live window previews with DWM thumbnails (drawn by Windows, no copies in HDE's memory), shown
  while the pointer rests on an app: click one to bring it forward, close it with its ✕ or a
  middle-click; a window menu (restore, move, minimize, maximize, close); middle-click an app or a
  pinned item for a new window; windows flashing for attention (from the shell hook) turn their app
  amber, and bring an autohiding dock out, until they're seen
- [x] Dock menus take the keyboard while open (Esc, arrows), then give the focus back to the
  window the user was in
- [x] As on the taskbar: Shift+click for a new window, Ctrl+Shift+click as administrator,
  Shift+right-click to restore, minimize or close all of an app's windows; something dragged onto
  an open app brings its window forward; one button per app or per window; a dock longer than its
  edge squeezes its items; the taskbar's Search, Task view, Widgets and Show desktop buttons
- [x] App IDs as the taskbar resolves them (also those programs set for all their windows at once)
- [x] Progress bars, badges and jump lists are sent to the taskbar through Explorer's interfaces;
  find out which can be received by HDE instead (as the tray can, v0.23), and list in the docs what
  can't (docs/explorer-inventory.md: flashing is received now; progress and badges only by taking
  Explorer's place for them, with v0.23; jump lists' Recent and Frequent can be read; tasks, custom
  categories, pinned items and thumbnail buttons can't; tasks and custom categories are read
  from their files since v0.33)

### v0.23: the notification area (done in v0.23.0)
- [x] Notification-area icons in a dock (or a small dock of their own), with their tooltips, left,
  right and double clicks, menus and balloon notifications forwarded to the app the same way
  Explorer does (balloons: Explorer shows them as notifications while it runs, also with its taskbar
  hidden, v0.25; HDE without Explorer, v0.32)
- [x] Works in both cases: **without Explorer's taskbar** HDE is the tray (the window apps look
  for); **beside it** HDE receives every message and passes it on to Explorer so both stay in step.
  The `TaskbarCreated` broadcast makes running apps add their icons again. Open-source projects that
  already do this (ManagedShell, behind RetroBar and Cairo) are worth studying; check their
  licenses before reusing any code
- [x] Progress bars and badges on docks, received the same way (the taskbar's `TaskbandHWND`
  window, `WM_USER+64/65/79/85`) and passed on to Explorer while its taskbar is there; optional,
  as it's undocumented (done early, with v0.22)
- [x] Jump lists' Recent and Frequent items in an app's menu on a dock (`IApplicationDocumentLists`;
  done early, with v0.22)
- [x] Hide, pin and order icons; an overflow menu
- [x] Runs in its own process if the spike shows it can take HDE down with it: a thread of its own
  is enough (programs never wait on HDE's screen work; if HDE stops, programs find Explorer's
  tray, which kept every icon)
- [x] Programs asking where their icon is (`Shell_NotifyIconGetRect`) get its place on the dock

### v0.24: system widgets (done in v0.24.0)
- [x] A small widget framework: widgets live in a dock, in a garden (widget gardens), or on their
  own on the desktop
- [x] One shared clock tick, updates only while visible, paused while a full-screen app or game runs
  and in battery saver (there: once a minute, so the clock's minutes stay right)
- [x] The widgets the Windows taskbar has: **clock** (several time zones) with a **calendar** month
  view, **volume** (Core Audio: devices, per-app levels), **network** (connection, and use per
  adapter from the interface counters), **battery**; plus **CPU, memory and disk** (active time
  from the disks' performance counters, and each drive's space)

### v0.25: no Windows taskbar needed (done in v0.25.0)
- [x] Optional, per screen: hide the Windows taskbar when a dock takes over, and always bring it
  back on exit, crash (watchdog) or uninstall. The user's taskbar settings stay as they are: the
  taskbar's window is hidden and the screen's work area widened without telling Explorer (which
  would take the band back), and done again when Explorer recomputes it or restarts
- [x] Win+number, Win+T and Win+B go to HDE's docks, where Windows allows it (not in programs run
  as administrator); the Windows key still opens Windows' Start (until v0.26)
- [x] Each Windows 11 update can change the taskbar, so this stays an option, off by default, and
  is checked against every new Windows build: HDE checks that hiding holds, and if it doesn't on a
  build (and its update), gives the taskbar back, tells the user, and tries again on the next one

- [x] One theme engine for everything: a theme (colors for light and dark, accent, font and size,
  corners) set in HDE's settings → *Appearance*, shown at once in every module's windows, menus,
  flyouts, docks, gardens and widgets; presets, `.humatheme` files to share, and "make everything
  follow the theme" for gardens and docks with looks of their own
- [x] Uninstalling leaves nothing behind (settings, registry keys, menu entries, the extension);
  all settings can be saved to a `.humasettings` file first and loaded again later
- [x] The docks' notification area as on Windows' taskbar: new icons wait behind the arrow, and
  icons are dragged between the dock and the overflow to choose which are always shown

### v0.26: Start menu
A list of the installed apps, and nothing else: no pinned apps, no recently used apps, no
recommendations.
- [x] **The apps:** the classic programs and the packaged (Store) apps, read from Windows' Apps
  folder (`shell:AppsFolder`, through the shell libraries, without `explorer.exe`), with their own
  icons. The Start menu's folders stay folders and open in place. An app installed since Start
  last looked is marked *New* until it's opened. An app's menu has *Open file location* and
  *Uninstall* (and *Run as administrator*)
- [ ] **Install:** an app Windows is still installing, marked *Install*. The Apps folder doesn't
  list apps before they're installed: this needs Windows' install queue (the Store's), which is
  only reachable through WinRT, a large dependency for one marker; still to find a lighter way.
  Left open on purpose: it moves to v1.0, where packaging may bring WinRT in anyway
- [x] **Two orders:**
  - **Alphabetical:** an *All* heading, then a heading per letter (`#` for names starting with a
    number or symbol, then A to Z), each followed by its apps
  - **User defined:** the user's own order, arranged by dragging; newly installed apps are added at
    the end, marked *New*, until they are moved
- [x] **Two views**, chosen from a *View: List / Grid* menu at the top right:
  - **List:** one app per row, its icon and name, with *New* under the name
  - **Grid:** icons in rows that fill the width, with the name under each (two lines at most, then
    cut short with "…") and *New* under it
- [x] **Search** as you type: apps first, then settings (Windows' own list of settings by task),
  files (Windows Search's index, the user's own folders) and HDE's actions (HDE's own search; the
  Command Palette's results join in v0.29)
- [x] **Every program found** (2026-12-11): besides the Apps folder, the programs Windows lists as
  installed, its App Paths and the desktop's shortcuts (as the Command Palette's *All Apps* finds
  them), only programs with windows of their own, not installers, helpers or console tools; found
  by name or program file ("winword"), by initials, with letters left out or one letter wrong
  (only when nothing matches better), the most opened first. The same matching in HDE's own search.
  The Command Palette's own app list can't be asked from outside (it's inside the palette, and
  nothing of it is kept on disk)
- [x] **The Command Palette's extensions' results** in Start's search (2026-12-11), through a
  bridge of HDE's (src/Huma.PaletteBridge, in PaletteBridge\ next to Huma.exe): a program of its
  own, started at the first search and ended with HDE or after five idle minutes, that finds the
  extensions as the palette does and starts them through COM, so one that hangs or crashes never
  touches HDE. Their commands and those on the lists they open (not galleries, nor lists of more
  than 150), and their fallback commands for the text typed (once typing pauses); a command runs
  in the extension, a page opens in the palette (`x-cmdpal://`). HDE's own extension and what's
  turned off in the palette's settings are left out; Settings → *Start* turns it off. Checked live
  with PowerToys', Virtual Desktops' and Segoe Icons' extensions. Not yet: pictures sent as data
  for icons (an icon file or glyph is used), and the palette's built-in providers (calculator,
  web search: inside the palette, not extensions)
- [x] **Power and account:** lock, sign out, switch user, sleep, hibernate, restart and shut down
  (never forced: Windows' own screen asks when something is unsaved), the user's picture and name,
  and shortcuts to Windows settings, the file manager and HDE's settings
- [x] Opens from the **Windows key** (a press on its own; Win+key shortcuts still reach Windows),
  a dock's start button or a shortcut (and a radial slice, v0.28); it appears next to the button
  that opened it, on any screen edge
- [x] Size, look and theme like the docks (HDE's theme, its own size setting)
- [x] Built when opened and released when it closes (or kept ready, a setting), so it costs
  next to nothing while closed
- [x] Windows' Start stays one setting away (Settings → *Start*, or turning the module off), and is
  what the Windows key opens while HDE's Start doesn't take it
- [ ] Later, to explore: more orders and views (open-ended, not part of v0.26: picked up when
  there's a concrete one to add)

### v0.27: more widgets
- [x] Now playing (Windows' media session: title, cover, play/pause), calendar events (from
  Windows' calendar if Windows allows it without a packaged app, otherwise in v1.0), notes, a timer
  and stopwatch, a folder or recent-files list, weather (opt-in, a service without an account,
  sending nothing but the place the user chooses)
  - Now playing calls Windows' media sessions through their ABI by hand (no 25 MB WinRT
    projection); its buttons go to the app shown, not whichever has just become current.
  - Windows' calendar (Windows.ApplicationModel.Appointments) needs package identity, so it moves to
    v1.0 with the packaged build. Meanwhile the calendar reads any published iCal (.ics) address or
    file: Google, Outlook, iCloud, with their repeat rules.
  - The weather is Open-Meteo's: nothing is sent until a place is chosen, then only its position
    rounded to about a kilometre.
  - Docks now follow a widget whose face changes length (a timer started, the weather arrived).
- [x] Widget layouts saved with desktop pages and snapshots: desktop widgets already showed on chosen
  pages; layout snapshots now keep them too (as a part the docks add to the gardens' snapshot), and
  widgets in gardens were in snapshots already

### v0.28: radial menu
- [x] Opens around the mouse pointer: hold a mouse button (middle, either side button, or right;
  a pen's barrel button usually comes as the right one), or a shortcut, or the *Open the radial
  menu* command (so a dock button or Start can open it), or a click with keys held (Ctrl + middle
  click, say; plain clicks are never taken). Nothing opens it until one is chosen, so
  turning the module on changes nothing
  - Its own low-level mouse hook, on its own thread. A quick click (shorter than the hold time,
    without moving) is given back to the program under the pointer, tagged so the hook lets it
    through; other injected input (pens, tablets, remote desktop) counts as any input
  - [x] Opening by a mouse gesture, no button held: a quick circle (either way round) or a quick
    shake. Strict on purpose: a circle has to turn a whole way round in under a second, be round
    enough and come back near its start; a shake needs four quick level strokes, so ordinary
    pointing never opens it
- [x] Slices with icons and names; a center action (closes the menu unless chosen); nested rings
  for submenus, each outside its slice; when the rings run out (a setting, 1 to 4), a submenu takes
  the first ring's place and the middle goes back; flick to choose without waiting for the menu to
  draw (the slice comes from the direction alone). Hold and let go on a slice, or let go in the
  middle and click; Esc, a right click or a click elsewhere closes it. Near a screen edge it moves
  in, pointer and all, so every slice of the first ring can be reached
- [x] Never takes focus (`WS_EX_NOACTIVATE`, and the mouse goes through it), so keys it sends reach
  the window it opened over: checked live, keys from flicks and clicks landed in the window under
  it, which stayed in front
- [x] Any action (the shared action editor); edited in Settings → *Radial menu* as a tree: drag
  files, folders and programs in, drag slices to move them (onto a submenu: into it), or use the
  buttons
- [x] Looks: size, ring count, opacity, icon size, names on or off, theme colors
  - [x] Blur behind the rings (a setting, off at first), drawn by HDE: what's on the screen there
    is taken once as the menu opens, blurred, and shown only inside the rings (cut again only when
    rings open or close). Windows' own blur behind a window was tried and fills the window's whole
    square, whatever shape the window is given. Being a picture, what moves behind the open menu
    stays still. Shows best with the opacity lowered
- [x] **Per program:** a menu for the program whose window is in front (by program file name),
  with a fallback menu for every other program
- [x] Recent and frequent slices (actions run from the menu, counted in its settings), a clipboard
  ring (the last 10 texts, in memory only, skipping what password managers mark as private, and only
  while the menu can be opened), window actions (minimize, maximize, close, always on top, next
  screen, snap left and right; also offered to every action as commands); import and export of
  menus (`.humaradial` files)
  - [x] Moving windows between virtual desktops: a *Move to desktop* slice (each other desktop, or
    a new one) and next / previous desktop window actions. Windows' public interface only moves a
    program's own windows, so another's is taken along: hidden, the desktop switched with Windows'
    own keys, and shown again there (never left hidden), then checked with the public call. Checked
    live: a test window went to desktop 2, in front there, and was gone from desktop 1
- [x] A **virtual desktops widget** (for docks, gardens and the desktop): a box per desktop, the
  wheel to go next or previous, a flyout to switch by name, make a new desktop, close the one in use
  or open Task View
- [x] Limitation noted (stays until v1.0): it can't send keys to programs running as administrator unless HDE gets
  `uiAccess`, which needs a signed program (v1.0). The settings page says so
### v0.29: the Command Palette everywhere
- [x] **HDE's search, for every module** (`HumaSearch` in the core): modules offer what can be
  found by typing, and Start and the Command Palette find the same things, in the same order: every
  module's commands, each settings section, the docks' other tabs (to switch to), every widget in a
  dock or on the desktop (its flyout opens, its tab shown first), the radial menus made for
  particular programs (to open anywhere), the desktop's other pages, Windows' virtual desktops (go
  to one, a new one, Task View). Titles starting with the text first, then a word starting with it,
  then containing it, then items where every word typed is in the title, where it is, or its kind
- [x] **The extension grows a HDE page** next to the gardens' one, and HDE's best match joins the
  palette's main list as you type. It asks HDE itself over a pipe of its own (`Huma.Search.<SID>`,
  this user only, served by the host whatever modules are on); choosing a result runs it in HDE,
  which lets itself come to the front (an empty input of its own, as for moved windows), since the
  palette had the last input. Checked live against the running HDE, asking the pipe as the
  extension does: finding, switching a dock's tab, opening a widget's flyout on another tab, a
  settings section, and Start coming to the front
- [x] **The palette as an action:** *Find in HDE…* opens HDE's page with a text typed (commands
  can now take a text: *Text* in the action editor), so a dock button, a radial slice, Start or a
  shortcut can open it on a given query; the gardens' page stays *Search gardens*. Without the
  palette or the extension, Start's search opens with the text (*Search in HDE's Start*)
- [x] Start's search shows the same results, under *In HDE*, with what each is and where
- [x] The extension is HDE's: installed or removed in Settings → *HDE* → *PowerToys Command
  Palette* whatever modules are on (Gardens' *Search and quick look* still offers it too), shown in
  the palette as *HDE*, and ended or removed by HDE itself when it's updated or uninstalled
- [x] Checked in the real palette (PowerToys 0.102, Command Palette 0.13): installed with the new
  button, the palette opened by link on HDE's page with *clock* typed showed only the clock widget,
  and choosing it opened its flyout. Found there: the palette asks a page for its items right after
  giving it the text, and not always again when they change, so both pages now wait for the answer
  (a few milliseconds; a second at most) before taking the text

### v0.30: window groups (like Stardock Groupy 2)
Moved ahead of HDE's own desktop and the study of running without Explorer (2026-12-11), which
follow it as v0.31 and v0.32.

A new module, *Window groups*, off until turned on: windows of different programs gathered into
one, with a tab for each.
- [x] **Grouping:** drag a window by its title bar onto another's to group them (a hint shows where
  it will go, and a key can be held to drag without grouping; Shift at first); drag a tab out to
  take it out, or onto another group to move it there. A group moves, resizes, minimizes and
  maximizes as one; only the tab in front is shown, the others behind it at the same place and size
  (nothing is hidden from Windows, so if HDE ends every window is simply there)
- [x] **Tabs:** in a strip above the window (over the title bar when there's no room above, as for a
  maximized window) or on the title bar, leaving the window's own buttons clear; the program's icon
  and the window's title; close (×), middle-click to close, reorder by dragging, a menu (take out,
  close the others, ungroup all, rename, save, never group this program). HDE's own tab look, in
  the theme's colours, rather than the Haiku tabs (those are for the Haiku theme's decor)
- [x] **Rules:** group a program's new windows automatically (with each other, or into a chosen
  group, made when its second window appears), programs never grouped, and a delay before a new
  window joins
- [x] **Keys:** next and previous tab (Ctrl+Win+PgDn/PgUp by default), take the window in front out
  of its group; on HDE's Shortcuts page, and offered as commands (docks, radial menu, Start, the
  Command Palette), with *Open a saved window group* taking the group's name
- [x] **Saved groups:** a group remembered by its programs and opened again together (each program
  started, its window joined when it appears); groups open when HDE ends (even unexpectedly) are
  grouped again when it starts, if their windows are still there
- [x] **Docks and Alt+Tab:** a dock shows a group as one button (the tab in front's icon and title,
  or the group's name) with its windows listed in their tabs' order, and clicking it goes round
  them; Windows' Alt+Tab still shows each window (Windows offers no way to change it), and bringing
  a hidden tab's window forward with it makes that tab the one in front
- [x] Checked live with test windows (a rule grouping them; the tabs, switching, moving, minimizing
  and restoring together, the next-tab command, closing, a dock's single button, the group back
  after HDE was ended and started again)
- [x] Checked live with the mouse (2026-12-11): a window dragged by its title bar onto another's
  groups them (and doesn't with Shift held), dropped on a group's tabs it joins, the group keeps
  its tabs when the window in front closes, tabs reorder by dragging along the strip and a tab
  pulled off the strip takes its window out with the mouse; a saved group with the same program
  twice opened from HDE's search, both windows grouped
- [x] Limits found and dealt with or noted (checked live with test windows):
  - a window that can't be made as small as the group (a program's smallest size) would stick out
    from behind the tab in front: the window in front grows to it instead, once (a window with
    tabs is never smaller than its biggest tab's smallest size). If the one in front can't grow
    either (a largest size of its own), the bigger tab is left showing behind it
  - a window that can't be made as big as the group stays smaller, hidden behind the tab in front
  - moved to another screen, the group and its strip follow; screens with different scaling
    weren't checked (this PC's two screens are both at 100%): the strip takes the scale of the
    window in front
  - programs that draw their own title bars (browsers, Office, modern apps) can be grouped; with
    the tabs *above* (the default) nothing of theirs is covered, but on the title bar, or when
    maximized (no room above), the strip covers the left of their title bar (browsers' own tabs)
  - programs run as administrator are left out (HDE can't move them) until `uiAccess`, v1.0
- PowerToys: FancyZones' Shift held while dragging (to snap to zones) also keeps the window out of
  any group, which is what's wanted there; its Win+PgUp/PgDn (between windows of one zone) are not
  HDE's Ctrl+Win+PgUp/PgDn (between tabs). HDE's Shortcuts page warns about PowerToys' shortcuts

### v0.31: HDE's own desktop
- [x] The desktop drawn by HDE (Settings → General → Desktop → "The desktop's items": *Drawn by
  HDE*, the default for new settings; settings from before keep *Explorer's own icons*): every
  standard garden draws its items (the "Drawn" style, whatever its own style, which is kept for
  Explorer's icons), and the loose items are drawn by a see-through layer over each screen's work
  area, on a grid of Explorer's cell size (`LooseGrid`, `LooseDesktop`). Nothing moves or parks
  Explorer's icons
  - the wallpaper: each page can have its own (Settings → General → Pages → *Wallpaper of the
    selected page*, filled, fitted, tiled or centered), drawn by HDE on every screen between
    Windows' wallpaper and the gardens' backdrops; blurred and Mica gardens show it too. A page
    without one shows Windows' wallpaper, untouched
  - a drop on a folder item puts the files in it, a drop on the Recycle Bin recycles them
  - loose items keep their cells (`LooseSpots` in config.json, per screen); taking over from
    Explorer, each item starts where its icon was; new ones fill the main screen column by column
    from the top left; one dropped on the desktop takes the free cell nearest the drop (files
    dropped from elsewhere too); a garden over an item moves it aside only while it's there; a
    screen that's gone sends its items to the main one, and they go back when it returns
  - click selects (Ctrl adds), double click opens, right click gives Windows' own menu (and a quick
    look), and dragging takes items into a garden, a folder, a program, or elsewhere on the desktop.
    Quick-hide and its exceptions, and Space's quick look, work on these items as on Explorer's
- [x] Explorer's desktop icons turned off while HDE's desktop runs (the desktop view's
  `FWF_NOICONS`, else View → Show desktop icons) and back when it stops: when HDE closes, at
  sign-out, on a switch to Explorer's icons, and after a crash (the watchdog, through
  `ExplorerIconsOffForHde`). Explorer's icons are first put back where they were (exactly, for
  items not moved meanwhile; else in the cell HDE showed them in), so the desktop looks the same.
  An Explorer restart is noticed and the icons turned off again
- [x] Desktop pages switch instantly (nothing to park); the old real-icon mode stays as an option
  while this matures
- [x] The real-icon mode's check of the desktop every 4 seconds made a safety net: every 30 seconds
  while Explorer's desktop list reports changes as events (v0.26's `DesktopChangeMonitor`, which
  already asked for a look on each change), and every 4 seconds only if it can't be subscribed to
- [x] Checked live on this PC's real desktop (180 icons, two screens; 2026-12-11, with the user's
  OK): `FWF_NOICONS` hides Explorer's icons (its icon list window is hidden) and nothing of it is
  saved (the desktop's `FFlags` unchanged); HDE drew all 180 items in 180 cells, around the
  default garden; closing HDE brought every icon back exactly where it was (0 moved); with HDE
  killed, the watchdog brought them back within a second (0 moved); a page wallpaper sits on both
  screens between Windows' wallpaper and Explorer's desktop view
- [x] When Explorer won't keep its icons off (seen 2026-12-17 on Windows 11 build 29728: it
  dropped `FWF_NOICONS` within a second, and HDE's hiding them again on every change made the
  desktop flicker and HDE's layer be rebuilt each second): having to switch them off again 3 times
  in 15 seconds (or finding them back 2 seconds after), HDE tries the View menu's way once, and if
  they're still back it switches to Explorer's own icons (the gardens arrange them) and says so in
  a balloon; an empty look at the desktop right after a full one is looked at again before it's believed
- [x] A faster start (measured 2026-12-17 on the installer's precompiled build, 183 desktop items):
  the first look at the desktop is read on a thread of its own, and drawn once the other modules
  have started, so they no longer wait for it (all running in 5–6 s, from 8–13); Explorer's icons
  go off right after HDE has drawn its own over them, off the UI thread too (no wait, and no empty
  desktop meanwhile); the items' icons are made on the worker threads that look them up, so drawing
  only takes them from the cache (`ShellInfo.Icon` is safe on any thread). The welcome opens before
  the modules start (in about 2 s), and they start behind it
- [x] Each module's start measured, and a third off it (2026-12-20, the installer's precompiled build,
  9 gardens and a dock, the computer busy; old and new in turns): every module started in 2.8 s, from
  4.4, and the desktop drawn in 3.7, from 5.3. Gardens 1.5 s (2.3), docks 0.26 (0.61), Magic snap 0.03
  (0.25), Start 0.01 (0.17), the wheel 0.05 (0.16). What took it: .NET working out how to read each settings file
  (now read on other threads while the theme and the splash screen get ready, `IHumaModule.Prepare`),
  a window for each shortcut (now one for all), the splash screen drawn 60 times a second (now 15),
  Gardens' settings written again in the middle of the start, and garden windows made at one place
  and then moved. Tried and left: JSON readers generated at build time and code compiled together with
  the framework's (as much compiled at start, or nearly)
- [x] Widgets and docks (2026-12-20): pointing at the virtual desktops' widget shows every desktop in
  small, live (`DesktopsPreview`, DWM thumbnails); the disk widget shows several drives, removable
  ones and discs too, and new ones by themselves if wanted (`DiskWidget`); the network widget lists
  the Wi-Fi networks in reach, searches again and connects to saved ones, with Windows' own list for
  new ones (`WiFiList`, also in the quick settings); a dock's items are unlocked to drag them in place, or
  dragged in a list in the settings with the dock following (`ItemMover`)
- [x] Every window's buttons, toggles (quick settings' tiles, mute), boxes and sliders take the
  theme's colors, so the dark theme has no light-gray Windows controls left
- [x] **Fluent (Windows 11) controls** as a third look beside Modern and Haiku (Appearance →
  Controls and menus; the Windows preset wears it): Microsoft's Fluent templates for WPF
  (dotnet/wpf, MIT), their sizes, glyphs and states (the accent pill on the chosen page or item,
  the accent line under the box being typed in, the slider knob's dot that grows, the default
  button in the accent, thin scroll bars that widen when pointed at), coloured from any HDE theme
  the way Windows works out its own (`Decor.Fluent.xaml`, `Theme.FluentBrushes`). WinUI 3 itself
  was weighed and left: it can't be hosted in WPF, every window would be rewritten, and its
  runtime takes more memory, not less
- [x] Tuning windows and icons, measured 2026-12-18: a see-through window keeps the memory it took
  for its pixels even hidden or closed (a whole screen at 2736×1824: about 58 MB; a quarter of it:
  15), so the mouse-gesture trail covers only the sign drawn so far, grown in steps, not the whole
  screen; the icon and thumbnail caches have a size budget too (16 and 32 MB) besides their counts,
  so zoomed gardens and Quick Look's 256 px pictures push older ones out instead of piling up.
  Windows were already made only when first needed; closing them after a while would free nothing
- [x] Settings in a clearer order: Appearance and Shortcuts, HDE's own page, the modules to use,
  then each module's page (only of modules that are on)
- [x] Start finds Windows settings and Windows' own tools by their English names too, when
  Windows is in another language ("feature" finds "Activar o desactivar las características de
  Windows"; the English name is shown under a setting found that way): the settings are read a
  second time in English on the apps' worker thread, and the tools' shortcuts are named in English.
  Store apps' names follow Windows' language list and stay as shown
- [x] Checked live 2026-12-18: the gesture trail grows with a long sign (a whole stroke right and
  down: 1292×798, not the whole 2736×1824 screen), moves its corner for a sign going up and left,
  and hides when the sign ends; the Fluent look's chosen and pointed-at pages, the scroll bar
  widening, a combo box's list and the menus look as in Windows 11
- [x] Text boxes' right-click menu (Cut, Copy, Paste) in the theme's look: WPF's own is a private
  kind of menu the menu style couldn't reach, so it stayed Windows' light one in every look
- [x] Start's search box in the theme's colours and look (it was Windows' white box, even dark)
- [ ] Still to check live with the mouse (not while the PC is in use): dragging between the layer,
  gardens, folder items and other screens; screens with different scaling (this PC's are both 100%)

### v0.32: without Explorer (study)
- [ ] Run as the user's shell (the per-user `Winlogon\Shell` value) in a test account, with
  `explorer.exe` started only as a file manager when a folder is opened. **Built, not yet tried
  live:** HDE's settings → *HDE* → *HDE as this account's shell (experimental)* writes the value
  (`"…\Huma.exe" --shell`, asked first; switching off or uninstalling deletes it, only if it's
  HDE's). Started as the shell, HDE does Explorer's sign-in duties (`ShellMode.cs`): sets the
  shell-ready events, starts the `Run`/`RunOnce` keys' and Startup folders' programs once per
  sign-in, less those Task Manager turned off (`StartupPrograms.cs`), sends `TaskbarButtonCreated`
  to new windows, takes progress and badges on its own tray window, shows programs' balloons
  (`BalloonToast.cs`), sets the work area for docks itself (`WorkAreas.cs`: `SHAppBarMessage`
  reaches HDE's tray window, which keeps no app bars), and registers Win+D, Win+E, Win+R and Win+I
  - checked: unit tests (Run-key commands split, Task Manager's switch, the shell value, docks'
    bands, balloons read from `Shell_NotifyIcon`). Still to do, by the user (it needs a sign-in):
    a local test account with HDE, the setting on, sign out and in; then check the startup
    programs, a folder opening as a window only, a dock's notification area with a balloon,
    maximized windows beside a reserving dock, the shortcuts, and getting Explorer back
    (docs/explorer-inventory.md → *Trying it*)
- [x] What Windows provides only through Explorer, and what HDE would need instead: virtual desktops
  (Explorer manages them), Win+X, Win+key shortcuts, the quick settings and notification panes,
  display and session events (Start is covered by v0.26). In docs/explorer-inventory.md → *HDE as
  the shell*: Win+X (v0.33) and the Win+key shortcuts are HDE's; display and session events come
  from Windows itself; virtual desktops, the notification center, quick settings, toasts and
  other programs' app bars have no supported replacement and are missing in this mode
- [x] A decision, from what the study finds: a supported "HDE as shell" mode, or staying beside
  Explorer. **Decided: HDE stays beside Explorer by default**; running as the shell is an
  experimental opt-in per account, for those who accept the gaps above. Revisited if Windows
  lets other shells host what Explorer keeps to itself

### v0.33: what similar programs have (from the feature check of 2026-12-11)
HDE compared with Fences 6, Start11 v3, Groupy 2, Winstep Nexus, Open-Shell, StartAllBack, Kando
and Flow Launcher: what they have that people would miss, most important first.
- [x] **HDE's own desktop by keyboard, and box selection** (Explorer's desktop has them; Fences
  keeps them, as it uses the real icons): arrow keys (to the nearest item that way, across screens)
  and Home/End, Shift adding; typing a name's first letters (the same letter again goes on to the
  next); Ctrl+A, Enter, Delete (to the Recycle Bin; Shift+Delete asks), F2 to rename, Ctrl+C / X / V
  (marked for Explorer as copy or cut, so either can paste the other's), Ctrl+Z (renames, moves,
  pastes and deletes made here: a deleted item comes back from the Recycle Bin, found by where it
  was), Shift+F10 / the menu key for Windows' menu, Esc; a rectangle dragged on empty desktop
  selects the items it touches (Ctrl adds), drawn across screens. The keys come through the desktop
  key hook while the desktop is in front (a click on an item puts it in front, as a click on
  Explorer's icons does), so Explorer's hidden icons never get them; others (Ctrl+Shift+N, F5) still
  go to Explorer. For screen readers each item is a named, selectable list item, and the selection
  is announced (`LooseDesktop.Keys.cs`, `RecycleBin.cs`)
  - checked: unit tests for the keys and for reading the Recycle Bin's records; recycling a file
    and bringing it back, live. Not yet live: the keys and the rectangle on the real desktop (they
    need the PC to myself), Narrator
- [x] **Jump-list tasks on docks**: what programs put in their taskbar menu besides recent and
  frequent files (a browser's "New private window", a player's "Play/Pause", pinned items, custom
  categories), after the recent files in an app's menu on a dock. Windows doesn't hand them to
  another program (v0.22); they're read from the files where Windows keeps each program's list
  (`%APPDATA%\Microsoft\Windows\Recent\CustomDestinations\<hash>.customDestinations-ms`, shell
  links each saved as `IPersistStream` saves it; the file named by a CRC-64 of the program's
  AppUserModelID in capitals), and run as the shell links they are (`JumpLists.Custom.cs`)
  - checked: unit tests (the hash against Explorer's file; a made-up file with a category, tasks
    and Recent between them; broken files); every list on this PC read (tasks and separators; none
    had a named category). Not yet live: clicking a task from a dock
- [x] **Windows run as administrator** in window groups and Haiku title tabs, as Groupy 2 does:
  through `uiAccess` once HDE is signed (v1.0), or a small helper started as administrator only
  when such a window is grouped (asked first, each time). Done with the helper (`AdminWindows.cs`,
  `Huma.exe --admin-helper`): asked when a drag would group a window run as administrator (and
  from the Appearance page for Haiku tabs, which never ask by themselves), then Windows' prompt;
  it lasts until HDE closes. It does only what groups and tabs need (move and size, never on top of
  everything; show, minimize, maximize, restore; caption off and on; start moving; close), only to
  top-level windows of programs run as administrator. HDE makes the pipe (this user and
  administrators only, one connection) and checks the helper is the process it started; the
  helper checks the pipe's other end is the HDE that started it (the same program); when HDE
  ends the helper puts back every caption it took off. Automatic grouping (by program) takes such
  windows only while the helper already runs; the title bar tint doesn't reach them
  - checked: unit tests (what the helper agrees to and refuses, dry run; captions remembered; the
    pipe handshake in-process: the right HDE obeyed, another refused, the helper ending with HDE).
    Not yet live: it needs Windows' administrator prompt answered, and a window run as administrator
- [x] **Updates**: HDE checks for a new version (a release on GitHub, at most once a day, off with
  a setting), says what's new, and installs it on request (the installer, then HDE started again,
  settings kept). No data sent besides the request itself (`Updates.cs`: GitHub's latest release,
  drafts and pre-releases left out; the `-x64.msi` taken only from the project's own release URLs
  and checked against GitHub's SHA-256 digest; announced once from the tray icon, a click opening
  the settings; HDE's page → *Updates*)
  - checked: unit tests (tags, a release's answer, drafts and installers from elsewhere left out,
    once a day). Not yet live: the project is private with no GitHub releases, so GitHub answers
    404 (shown as "no releases are published yet"); a release must be published, and the repository
    public, before HDE can find one
- [x] **A Win+X menu of HDE's own** (Start11, StartAllBack and Open-Shell replace it): the same
  entries (apps and features, power options, device manager, terminal, task manager, settings,
  file manager, shut down or sign out…), themed like HDE's menus, on Win+X and a right-click on
  the docks' start button. Needed if v0.32 decides for HDE as the shell; useful before that too
  (Start's module: `QuickLinks.cs` and `QuickLinkMenu.cs`, Windows 11's entries in its order with
  the same letters, Mobility Center left out; Win+X caught by Start's Windows-key hook only while
  the setting is on; Shift+right-click keeps the start button's own menu)
  - checked: unit tests (the entries, a letter of its own for each in English and Spanish, the
    terminal found). Not yet live: Win+X and the right-click (they need the PC to myself)
- [x] **The radial menu with a pen, touch or a gamepad**, as Kando does: pen and touch open it
  with a press and hold (or the pen's barrel button) and choose by dragging towards a slice; a
  gamepad opens it with a chosen button and chooses with a stick (XInput), the trigger or A to
  select, B to go back. Pen and touch: Windows turns a press and hold (and the pen's button) into
  a right-click marked as a pen's or a finger's (`0xFF5157xx`); with the setting on, the radial
  hook takes that right-click and opens the menu there, and a tap chooses (dragging while holding
  would take every drag from touch programs, so it isn't done). Controller: `Gamepad.cs` polls
  XInput (50 ms closed, 16 ms open, empty slots every 2 s); the menu opens over the window in
  front; either stick points into the ring entered, A chooses or enters a submenu's ring, B backs
  out. Both off at first
  - checked: unit tests (pen and touch told from the mouse, button presses, the sticks' dead zone
    and directions, the settings). XInput loads on this PC; not yet live: no controller, pen or
    touch screen here

### v0.34: what's missing without Explorer
How each feature lost without Explorer comes back: [docs/without-explorer-plan.md](docs/without-explorer-plan.md).
Most missed first; most work only when HDE is the shell.
- [x] Volume and media keys, with HDE's own overlay (`MediaKeys.cs`, `KeyOverlay.cs`: the shell
  hook's `HSHELL_APPCOMMAND`, answered only while there's no Explorer taskbar; volume in Windows'
  2% steps, a volume key unmutes; play/pause, next, previous, stop to what plays now, the overlay
  showing it). Brightness's overlay still to do (the keys themselves work: the firmware changes it)
  - checked: unit tests (reading the command, the steps). Not yet live: needs Explorer gone
- [x] The remaining Win+key shortcuts: Win+number/T/B (any shown dock takes them without
  Explorer), Win+P, Win+Shift+S, Win+A (quick settings), Win+N (notifications), and Win+arrows
  (`WindowSnap.cs`): Win+Left/Right put the window in front on that half of its screen (again:
  on to the next screen; the other way: back where it was), Win+Up maximizes, Win+Down restores
  then minimizes. **PowerToys FancyZones:** it has no way for other programs to use its zones
  (its layouts are JSON, but its built-in ones are computed from tables inside it), but with its
  "Override Windows Snap" on, its keyboard hook takes Win+arrows before HDE's hotkeys and uses
  its zones, with or without Explorer. HDE's settings say so, with a button to its page, when
  FancyZones runs with that option off
  - checked: unit tests (halves, what each press does, the screen beside, reading FancyZones'
    setting); FancyZones read-only on this PC. Not yet live: needs Explorer gone
- [x] Other programs' app bars answered by HDE's tray window, their bands kept clear with the docks'
  (`TrayService.AppBars.cs`; the work areas moved to the core, `WorkAreas.cs`, shared by docks and
  programs). Register, remove, where a bar may go and setting it (answered in the program's shared
  memory), the taskbar's place (the first band on the main screen), auto-hide bars per edge and
  screen; bars told when their band moves and when a program goes full screen; bars of programs
  that ended let go. Only a program's own windows; at most 32 bars
  - checked: unit tests (the message as shell32 sends it, the bands). Not yet live: needs Explorer gone
- [x] Explorer's shell service objects (volume, battery, safely remove, Bluetooth, security
  icons) started when HDE is the shell (`ShellServices.cs`): in a process of their own
  (`Huma.exe --shell-services <pid>`, ending with HDE), only the five known to make tray icons,
  only without Explorer (`IOleCommandTarget::Exec`, `CGID_ShellServiceObject`, open and close)
  - checked: unit tests (which are started); with Explorer running the helper ends at once,
    starting nothing. Not yet live: needs the test account (some may expect Explorer)
- [x] Spike: what arrives when a program adds thumbnail toolbar buttons. **They can be read:**
  `WM_USER+76`/`+77` carry the program's shared-memory handle (the count, then 540-byte
  `THUMBBUTTON`s with 32-bit icon handles), borrowed with `SHLockShared` and the program's process
  ID; the program frees it. Docks' previews show them and click them as Explorer does; the message
  goes on to Explorer unchanged. Beside Explorer too, with *Show programs' progress and badges*
  - checked: two spikes, across processes (the second: the handle isn't the receiver's); unit tests (reading, refusing blocks that lie,
    updates by mask). Not yet live: a real player's buttons on a dock
- [x] Notifications without Explorer: Windows' toasts read from Windows' own database
  (`ToastStore.cs`: `wpndatabase.db`, read-only through Windows' `winsqlite3.dll`; its IDs are the
  listener's, checked), watched for changes; new ones pop up in the bottom right corner (three at
  most, seven seconds, reminders and calls stay), and all are in HDE's notification center (Win+N:
  newest first, Clear all, Do not disturb). Texts, local pictures (web ones aren't fetched), text
  boxes, choices and buttons. A click tells the program as Windows does (`ToastActivation.cs`):
  protocol links opened; desktop programs through their notification activator
  (`INotificationActivationCallback`, found under `AppUserModelId` in the registry or in their
  Start menu shortcut) with the arguments and what was typed; packaged apps through Windows'
  activation manager; else the app started. Closed, clicked or cleared ones leave Windows' list too
  (`NotificationListener.cs`, the listener's ABI by hand)
  - checked: unit tests (toast XML, old templates, local pictures only, how a click is delivered,
    which ones pop up); read-only on this PC: the listener's access through the hand-made ABI,
    the database read (counts only). Not yet live: needs Explorer gone, and a check that Windows
    still stores notifications with no shell showing them
- [x] Quick settings (`QuickSettings.cs`; Win+A as the shell, and the `huma.quicksettings` command
  for docks, the radial menu and shortcuts, also beside Explorer): volume, mute and the sound
  output; brightness (`Brightness.cs`: built-in screens through the display driver, external ones
  through DDC/CI, set a moment after the slider stops); Wi-Fi networks, connecting to saved ones and
  disconnecting (`WiFi.cs`, Native Wifi; Windows lists networks to desktop programs only with
  location access, and then the panel says so and opens Location settings); the battery; buttons
  for Bluetooth, project, night light, energy saver, accessibility, Settings and the notification
  center. Still Windows' Settings: Bluetooth's and airplane mode's switches, night light, energy
  saver, hotspot, keyboard layout
  - checked: unit tests (brightness levels, the network list); read-only on this PC: brightness
    read through DDC/CI (67 ms), the Wi-Fi adapter found and Windows refusing the list without
    location access (5). Not yet live: the panel on screen, setting brightness
- [x] HDE's Alt+Tab and Win+Tab, with live previews (`TaskSwitcher.cs`, as the shell with no
  Explorer): Windows' order of windows (the most recent first), filtered like a taskbar (cloaked
  windows left out), each with its icon, title and DWM picture. Alt+Tab: Tab or the arrows move,
  Shift back, letting go of Alt brings the window forward (a dummy key first, so the window in
  front doesn't open its menu bar), Esc gives up. Win+Tab: the same, staying open until a click,
  Enter or Esc. The keys through a low-level hook on its own thread
  - checked: unit tests (the first choice, going round). Not yet live: needs Explorer gone
- [x] HDE's own virtual desktops (`HdeDesktops.cs`, as the shell with no Explorer): up to 9;
  switching hides the windows of the desktop left (with their dialogs) and shows those of the one
  chosen, bottom first so their order comes back, the last used in front. Win+Ctrl+D adds one,
  Win+Ctrl+F4 closes it (its windows join the one before), Win+Ctrl+Left/Right switch,
  Win+Ctrl+Shift+Left/Right take the window in front along; an overlay shows "Desktop N". HDE's
  own windows and pinned ones stay on every desktop; windows run as administrator can't be hidden
  and stay too. Hidden windows always come back: when HDE stops or ends, and after a crash at its
  next start (their handles kept in a volatile registry key)
  - checked: unit tests (reading the record, nothing moving before it starts). Not yet live: needs
    Explorer gone
- [x] HDE's desktops joined with the rest of HDE: while they run, `VirtualDesktops` and
  `VirtualDesktopControl` answer from them instead of Explorer's registry, so gardens and widgets
  shown on some desktops, the radial menu's *Move to desktop*, the desktops widget and Task view
  (HDE's Win+Tab) all follow them. Each desktop has a lasting ID by its place (so a garden kept
  for desktop 2 finds it after a restart). A pin command (`huma.desktops.pin`, for docks, menus
  and keys) shows the window in front on every desktop, or no longer
  - fixed on the way: windows were recorded as hidden only if they had hidden already, but
    `ShowWindowAsync` returns at once: now every window sent away is recorded
  - **Checked: Windows' virtual desktops are Explorer's, not DWM's.** Their code
    (`twinui.pcshell.dll`) is loaded by `explorer.exe` (and `sihost.exe`), not `dwm.exe`; the
    object they're reached through (`ImmersiveShell`) has no server registered: a running Explorer
    provides it. DWM only draws: windows on other desktops are cloaked with
    `DWM_CLOAKED_SHELL` (3 such windows on this PC's second desktop), the shell asking. HDE
    can't cloak other programs' windows (`DWMWA_CLOAK` is for a program's own), so it hides them
- [x] AutoPlay and ejecting drives (`Drives.cs`, as the shell with no Explorer): new volumes from
  Windows' broadcast (USB drives, discs, USB hard disks; not partitions or network drives); the
  AutoPlay setting for removable drives is followed (open the folder, nothing, or ask; other
  programs' handlers need Explorer, so HDE asks). The pop-up offers *Open folder* and *Eject*;
  ejecting asks Windows to eject the drive's device (`CM_Request_Device_Eject`), and says when a
  program is still using it
  - checked: unit tests (the letters, the AutoPlay choice); the device lookup read-only on this
    PC's disks. Not yet live: plugging a drive in with Explorer gone
- [x] Windows' wallpaper slideshow (`WallpaperSlideshow.cs`, as the shell with no Explorer): when
  Settings → Background is *Slideshow*, HDE changes the picture at Windows' interval, in order or
  shuffled, from the folder in `slideshow.ini` (a path or an item ID list) and the folders in it;
  for this session only, so the setting stays a slideshow. Not pausing on battery
- [x] Spotlight as the background without Explorer: one picture a day from the Spotlight pictures
  Windows already keeps here (desktop Spotlight's and the lock screen's wide ones; nothing
  downloaded)
  - checked: unit tests (a picture a day); read-only on this PC (5 wide pictures of the lock
    screen's 10). Not yet live; Spotlight's background setting (`BackgroundType` 3) unconfirmed
- [x] The brightness keys' overlay without Explorer (`BrightnessOverlay.cs`): Windows reports the
  built-in screen's brightness (`GUID_VIDEO_CURRENT_MONITOR_BRIGHTNESS`); HDE's overlay shows each
  change (not the first report, nor while its quick settings are open)
  - checked: unit tests; registering works on this PC, which has no built-in screen, so no
    reports. Not yet live: needs a laptop with Explorer gone
  - checked: unit tests (the order, shuffling, the interval, reading `slideshow.ini`). Not yet
    live: no slideshow is set on this PC, and it needs Explorer gone
- [x] Pinned jump-list items (`JumpLists.Pinned.cs`, beside Explorer too): read from the app's
  `AutomaticDestinations` file (an OLE compound file read in memory: `DestList` gives the pin
  order, each entry's stream is a shortcut) and listed first in the app's dock menu
  - checked: unit tests (both `DestList` layouts, a cut-off stream); read-only on this PC, every
    pinned item read with its title. Not done: pinning from HDE (it would write Explorer's file)

### v0.35: desktops and app sets
- [x] Desktops named (Home, Work…): beside Explorer through Explorer's internal interface
  (`ExplorerDesktops.cs`: the Windows 11 24H2 layout, which this Windows also answers to, used only
  after a read-only check against Explorer's registry: the count, the IDs in order and the
  desktop in use), so Task view shows the names; as the shell, HDE's own desktops' names, kept
  in `desktops.json`. Settings → *Desktops and app sets*
  - checked: the read-only calls against the registry on this PC; renaming live (with the user's
    leave): the second desktop named "HUMA test", Explorer recording it, the first untouched, then
    its name cleared (the value gone, as before) and shown as "Desktop 2" again
- [x] Moving any window to a desktop without switching there, beside Explorer (the same
  interface; the public way, which switches, when it doesn't match). Also used by the radial
  menu's *Move to desktop* instead of hiding and showing the window
  - checked live on a test window of HDE's: to the other desktop and back, the desktop in view
    unchanged, Windows' public call agreeing where it is
- [x] Apps that always open on a desktop (`AppDesktopRules.cs`): each new window of the app is
  sent to its desktop as it appears (a few tries while Explorer makes its view), without switching
  - checked live: a test program's new window went to the other desktop, the one in view unchanged
- [x] App sets (`AppSets.cs`): the open windows saved as a set (app, frame, maximized or minimized,
  screen and its work area, desktop); opening switches to the set's desktop, moves apps already open
  into place (optional), starts the others and places their windows as they appear (30 s at most),
  on the same screen in proportion if it changed, or the main one. Each set is an action and can
  have keys (HDE's *Shortcuts* page); saving the open windows is a command too
  - checked: unit tests (finding desktops by ID or name, matching apps, placing on a changed screen,
    saving and reading back); live with test windows: captured with the right frame and desktop,
    an open one moved into place, a new one started, placed and sent to the other desktop without
    switching
- [x] PowerToys Workspaces offered as actions (*PowerToys: …*), read from its `workspaces.json`
  and opened with its own launcher (`PowerToys.WorkspacesLauncher.exe {id} 1`)
  - checked: unit tests (reading the file). None made on this PC, so none opened yet

- [x] Third security pass (what came since the second: v0.32 to v0.35), on what other programs can
  put in front of HDE:
  - fixed: a notification's *protocol* click opened any address, so an app (a sandboxed one too)
    could make a click start a program (`file:`, a path) or run a command (`ms-msdt:`,
    `search-ms:`…). Now only addresses that can't do that are opened; the app is opened otherwise
  - fixed: a notification's picture could be on another computer (`\\server\share`), and just
    asking whether it exists would send this user's sign-in (NTLM) to it. Network and device paths
    are refused before anything touches them
  - fixed: notification XML read with DTDs refused (entities could make it huge)
  - hardened: only an ID goes on PowerToys' launcher's command line
  - looked at and fine: the admin helper (its pipe only for this user and administrators, each end
    checking the other's process and program, five commands, only for windows of programs run as
    administrator, never topmost); Wi-Fi (saved profiles only, names at most 32 bytes); thumbnail
    buttons (read no further than the block's size or its memory); the hidden windows' record
    (sandboxed programs can't write it); jump lists and app sets (started as Explorer would, from
    this user's own files); the log (no notification text or window titles)
  - kept, as Explorer does: app bars' messages name their process themselves (Windows' own
    protocol), so a program could have HDE answer into another program's shared memory of the same
    user. Only as the shell, with no Explorer
  - checked: unit tests for each fix
- [x] Optimization pass on v0.34 and v0.35, on what costs while HDE is idle:
  - notifications (as the shell): the check every 5 seconds reads Windows' database only if it or
    its write-ahead log changed, instead of reading and parsing every notification each time
  - apps that open on a desktop: Windows' events of every program's windows showing are listened to
    only while there is a rule (none by default), and starting asks no window which app it is
  - app sets: while waiting for the apps' windows (every 300 ms, up to 30 s), only new windows are
    asked which app they are, not every open window
  - Spotlight: its pictures looked for (each one's header read) once a day, not every minute
  - checked: unit tests; live again with test windows (a set reusing and starting windows, a rule
    listening only once made)
- [x] Source tree and modules: each feature that can be left out is a module of its own, never
  loaded when off
  - the Command Palette extension in src/Huma.CommandPalette (it serves all of HDE). Modules one level
    deep (src/Modules/Gardens, not src/Modules/Gardens/Gardens)
  - Desktops module: desktop names, apps that open on a desktop, app sets, PowerToys Workspaces
    (on at first). The plans file stays in the core: HDE's own desktops read their names from it
  - QuickSettings module: the panel, brightness, Wi-Fi (on at first)
  - Shell module: everything HDE does in Explorer's place (sign-in duties, the system's tray
    icons, notifications, its own desktops, Win-key shortcuts, AutoPlay, the wallpaper slideshow,
    the overlays). Loaded only when HDE was started as the shell; not in the module list (the
    "HDE as the shell" switch is its switch). Before, its code was in the core and the program
  - modules reach each other only through commands (ShellPanels names them) and the core's
    OwnDesktops, which the Shell module provides; none references another
  - checked: unit tests (each module's in its own test project); every module's assembly loads
    with its mark; live checks as the shell still need the test account

### Next: what other desktop environments have (from the feature check of 2026-12-15)
HDE compared with KDE Plasma 6, GNOME 47, macOS 15, Cinnamon and Windows 11's own shell: what they
have that HDE lacks, most important first. Some only matter as the shell, where Explorer no longer
gives them (those are marked; each needs checking on the test account first).
- [x] **Screen corners and edges**: an action when the pointer is pushed into a corner or held at
  an edge (GNOME's Activities corner, macOS hot corners, Plasma's screen edges). Any HDE action:
  overview, show desktop, Start, quick settings, a radial menu, an app set. In the Gestures module,
  off at first: no hook, the pointer polled every 100 ms only while a spot has an action
  (`ScreenSpots.cs`); corners after 150 ms (or at once), edges after 600 ms; only edges with no
  screen beyond; once per visit; never with a button held; not over full-screen programs unless set
  - checked: unit tests (which spot, open edges, the screen's scale, delays); live: a corner ran
    its action once per visit, an edge not too soon and then once
- [x] **More window placing**: quarters and thirds by keys, dragging a window to an edge or corner
  to snap it (as the shell this goes with Explorer, to check), and a layout picker on the maximize
  button or a key (Windows 11's snap layouts, Plasma's tiling, macOS 15's tiling). FancyZones'
  zones stay used when it takes the keys. The Placing module: Ctrl+Win+Alt keys (halves cycling
  to two thirds and a third, quarters, thirds, center, maximize, back), each in HDE's shortcuts so
  PowerToys' and others' clashes show; dragging to an edge through WinEvents (no hook) with an
  outline, on when Windows' own snapping is off or absent and FancyZones isn't running; a layout
  picker on resting over a maximize button (found by WM_NCHITTEST, on when Windows' own flyout
  isn't) or by Ctrl+Win+Alt+Z (`Placements.cs`, `WindowPlacer.cs`, `DragSnap.cs`, `MaximizeHover.cs`)
  - checked: unit tests (every place, cycling, drag zones, keys unique and parsed, settings); live
    with test windows in a process of their own: every key placed the window right, the picker
    opened by its key and closed by Esc, resting on the maximize button opened it and a part
    placed the window, a fixed-size window dragged to an edge showed the outline and snapped; the
    virtual desktop, Narrator and colour filters were untouched (Ctrl+Win+Enter and Ctrl+Win+C,
    Windows' own, are left alone)
- [x] **Window rules**: beyond "this app opens on that desktop", a new window of an app put on a
  screen, at a size and place, maximized, on top, or on every desktop (Plasma's window rules). The
  Desktops module's rules, widened (`WindowRules.cs`, `WindowRule` in desktops.json; the rules of
  v0.35 read as before): desktop or "where it opens"; place and size taken from one of its windows
  (in proportion on another screen setup, the main screen if its screen is gone; put again once if
  the program moves itself back); normal, maximized or minimized; always on top; on every desktop
  (HDE's own desktops). "Apply now" puts the app's open windows in place too
  - checked: unit tests (what a rule does, placing on the same and a missing screen, older rules);
    live with a test window of its own: placed, on top, and put back by "Apply now". Not yet live:
    on every desktop (as the shell)
- [x] **An overview with the desktops**: the windows of the desktop and a strip of the desktops,
  windows dragged between them, a new desktop added there (GNOME's Activities, macOS's Mission
  Control, Plasma's Overview). Win+Tab (as the shell) now has the desktops above the windows: a
  click goes to one (and the overview opens again there), a window's picture dragged onto one
  sends the window there, "New desktop" adds one; it opens on an empty desktop too
  (`TaskSwitcher.cs`)
  - not yet live: it needs the test account as the shell (beside Explorer, Win+Tab is Explorer's)
- [x] **Answers in search**: a calculator, unit and currency conversion, and a web search as the
  last result (KRunner, Spotlight, GNOME's search). PowerToys' Command Palette has some of them;
  HDE's own search (Start, Gardens) has none without it. Now in the core (`Answers/`), shown by
  Start's and the desktop's searches: sums (operators, powers, percent, functions, π and e,
  multiplication left out, the language's decimal comma), units (8 kinds, English and Spanish
  names), currencies (the ECB's daily rates, fetched only when a conversion is typed, at most
  every 12 hours, kept in HDE's folder), and last a web search (6 engines or an address of one's
  own) or the web address typed, opened. Clicking a result copies it. Each one turned off on HDE's
  page
  - checked: unit tests (71: sums and non-sums, both languages' numbers, conversions, rates and
    the bank's file, order of answers, dates, engines, addresses and file names). Live: Start's
    search shown with temporary settings gave the sum, the conversion, the currency at rates just
    fetched from the bank, the address and the web search last. Not yet live: the desktop's search
    (it needs Gardens running on the desktop)
- [x] **Reopening the last session**: the apps open at sign-out started again at sign-in, in their
  places (Plasma, GNOME, macOS's "reopen windows"). Desktops module, off at first: saved as an
  app set when the session ends, taken and opened 15 s after HDE's next start, without switching
  desktops (`LastSession.cs`)
  - checked: unit tests (taken once, forgotten when off). Not yet live: it needs a sign-out
- [x] **Touchpad gestures as the shell**: three- and four-finger swipes for the overview, desktops
  and show desktop are handled by Explorer (to check); without it they'd need HDE. Gestures module
  (on at first): the precision touchpad's contacts read through raw input (HID reports, HidP), swipes
  and taps with three or four fingers told apart (`TouchpadRecognizer.cs`), each set to an action,
  Windows' own at first. Answered only as the shell at first (beside Explorer the touchpad isn't
  even read), or always. Its own commands: overview, show desktop, next and previous desktop, the
  window before, minimize, maximize or restore
  - checked: unit tests (swipes each way, once per touch, two fingers ignored, taps, late fingers,
    settings); registering for the touchpad works here. Not yet live: this PC has no touchpad.
    Still to check: whether Windows still does its own gestures without Explorer (then both act)
- [x] **Mouse gestures** (StrokesPlus, browsers' mouse gestures; asked for 2026-12-15): hold keys
  (Ctrl+Alt at first) or the right or middle button and draw a sign: up to six straight strokes,
  each set to an action. The sign and its action are drawn on the screen while made; a click or
  another key calls it off; a key that does nothing goes before the keys' release (no menu, no
  Start); a button's plain click is given back. Off at first; signs recorded by drawing them on
  the settings page (`MouseGestureHook.cs`, `StrokeRecognizer.cs`)
  - checked: unit tests (strokes, wobbles, too small, too many, the screen's scale, keys); the
    hooks go in and out, the page builds. Live with a test window of its own: Ctrl+Alt and a
    sign ran its action with the sign drawn on the screen; a click on the way, or other keys, ran
    nothing; with the right button a sign ran its action without a right-click reaching the
    window, and a plain right-click was given back. (Injected keys are left alone by the hook, so
    the end came from the keys being up at the next move; a real release ends it at once)
- [x] **The input language switcher as the shell**: Win+Space and the language indicator are
  Explorer's (to check); without it a switcher of HDE's own. Win+Space (Shift+Win+Space back)
  opens the keyboard languages, the one in use marked; letting go of the Windows key switches the
  window in front (WM_INPUTLANGCHANGEREQUEST, as Windows' own does). "Next keyboard language" is a
  command too, for a dock button or the radial menu (`LanguageSwitcher.cs`). If Windows still
  takes Win+Space without Explorer, its own switcher stays
  - checked: unit tests (names, numbering, going round); the 2 languages of this PC found. Not
    yet live: as the shell. A tray indicator of the language is still to do
- [x] **A wallpaper per desktop** for HDE's own desktops (Windows 11 and Plasma have one per
  desktop): chosen on the Desktops page, shown for the session only while that desktop is in use,
  the wallpaper from before put back elsewhere; the slideshow waits meanwhile
  (`DesktopWallpapers.cs`). Per screen for the slideshow: not done
- [x] **Desktops per screen** (macOS's "displays have separate spaces", Plasma's option): each
  screen switching on its own (off at first). HdeDesktops keeps a desktop shown per screen and
  hidden windows per screen and desktop; switching acts on the screen of the window in front (else
  the pointer's); closing a desktop closes it on every screen. Changing the setting, or a screen
  coming or going while it's on, shows every window again
- [x] Caps Lock and Num Lock shown in the key overlay (as the shell; raw input, no keyboard hook:
  `LockKeys.cs`); Night light switched from quick settings (`NightLight.cs`: the CloudStore state,
  `02 01` in its inner record while on, its time rewritten; right-click opens its settings)
  - checked: unit tests (Night light against the state this PC's Windows wrote, off and on and
    back; other shapes left alone; lock keys once per press; pictures; per screen before starting);
    Night light's state read here. Not yet live: switching Night light (it changes the screen of
    whoever is using the PC), the lock keys and desktops as the shell
- Not planned: a global menu bar (Windows programs draw their own menus), activities (desktops and
  app sets cover them), phone integration (Windows' Phone Link does it)

### After 0.36.1: placing docks
- [x] **Docks dragged along the screen** (per dock, off at first): by a grip or any empty part, onto
  an edge (anywhere along it) or left floating, in a row or a column (`DockDrag.cs`)
- [x] **A dock that fills its edge like a taskbar:** square, the notification area at the far end
- [x] **Docks in front while a shortcut is held** (Win+Alt+C at first)
- [x] **When each dock shows is its own:** with a full-screen program on its screen it stays in front
  or steps behind, chosen per dock (`FullScreenPrograms.cs`); one that hides itself waits only for
  its own menus and previews, not another dock's
- [x] **Gardens always under docks** (`DesktopLayer.cs`): also docks below windows, while peeking,
  when Explorer moves the desktop's windows, and behind a full-screen program
  - checked: unit tests; real dock windows on a hidden desktop (the order in each case, a whole drag
    with a simulated pointer). Not yet live: a real mouse, real gardens and Win+D

### After 0.36.2: magic names, a trail with style, a welcome for all of HDE
- [x] **The modules' names:** Gestures → *Spells* (Hechizos), the radial menu → *Magic wheel* (Rueda
  mágica), placing windows → *Magic snap* (Ajuste mágico), window groups → *Magic tabs* (Pestañas
  mágicas). Folders, namespaces, module ids, settings files and action names too (an earlier
  install's settings for these modules start over)
- [x] **Desktops and app sets split in two modules**, each on or off by itself: *Magic desktops*
  (names, wallpapers, window rules) and *Magic sets* (app sets, the last session reopened); the list
  of open windows they share moved to Huma.Core
- [x] **The spell trail's style:** line, glow, comet, rainbow, sparks, bubbles or stars
  (`TrailPainter.cs`), drawn only while there is something to move; tried on the settings page
- [x] **The welcome redone for all of HDE** (`WelcomeWindow.cs`, `WelcomeKit.cs`): the steps down the
  side; the look (shown at once, kept at Finish); the modules, desktop and magic; then each chosen
  module's own page (`IHumaModule.Welcome`), also for a module that starts off (loaded only to ask,
  its answers saved for when it starts); a last page with what will happen
  - checked: unit tests (every module's pages made and finished without it running); live, every
    page in Spanish
- [x] **Quick settings' button on the dock from the welcome:** ticked at first on its page, put before
  the first dock's notification area at Finish (`ShellPanels.AddToDock`); not offered without docks

- [x] **Magic look:** the preview is HDE's own, not Gardens' (`Huma.Core/Look`, `MagicLookPanel.cs`): its
  settings in huma.json, a section on HDE's page and a page of the welcome
- [x] **Magic start and Magic docks:** Start and Docks named as the rest (folders, namespaces, ids and
  settings too: an earlier install's settings for them start over)
- [x] **The taskbar stays hidden on any Windows build:** the check that gave it back took a dock thicker
  than the taskbar (or the taskbar's auto-hide) for a failure; now it's never given back while a dock
  asks for it, and one that shows anyway is made see-through
  - checked: unit tests; live on build 29728 with auto-hide on, hidden for 20 seconds and given back
- [x] **The first gardens:** Windows' icons (This PC, the Recycle Bin…) get a garden too; the garden for
  new items is laid out with the rest, so none goes over another; Auto arrange and Align to grid are
  asked about on the welcome's page, not in a message
- [x] **Start ready at once** (apps and icons read a moment after HDE starts, then kept), opened centered
  on its button, to its left or to its right; the theme's scroll bar
- [x] **PowerToys in the welcome:** where it isn't installed, a page of its own offers to install it, before
  the pages that can use it (the search, magic look)
- [x] **The first dock in the welcome:** its edge and place on it, length, icon size and hiding by itself,
  shown on the dock at once and undone if the welcome is skipped
- [x] **The BeOS decor on docks:** square, a raised edge, raised buttons, the app in front pressed, the
  tab shown yellow
- [x] The dock grows before its new button shows (it was cut at both ends for a moment); the last
  session opens at once; only the Line style draws a line (the glow, comet and rainbow are separate lights);
  Magic tabs' pages showed the gardens' tabs text (same string key; a test now keeps keys apart); progress and badges on at first; a
  double-click on the tray icon opens the settings
- [x] The first gardens left out the user's folder (its icon goes by its path): it goes with Windows' icons now
- [x] Links' icons: a blank page in gardens (asked for from the wrong kind of thread), and Windows' link icon when
  a link's own icon file is gone (a game uninstalled)
- [x] **Add a dock** asks where (screen and edge, or floating), also from a dock's menu, and starts with the last dock's look, empty
- [x] **Remove this dock…** (asks first), **Clock** (on or off) and **Add a widget** in a dock's menu, and under *This dock* in its
  items' menus (widgets could only be added from a tab's menu); the first dock comes with a clock
- [x] On at first: the last session's apps reopened at sign-in, and the magic wheel opened by holding the
  middle button or by a pen's or finger's press and hold
- [x] **Splash screen** while HDE starts, in the user's theme: each module's icon lights up as it starts, a bar and the
  module's name. On a thread of its own (the modules keep the UI's busy); the first start's welcome opens after it, ready to use
- [x] **Icons** for every module and settings page (the splash, the settings, the welcome), and a new one for HDE:
  an H with a spark, instead of four squares much like Windows' logo
- [x] The welcome's page of Magic desktops puts the desktops' widget on the first dock, beside the start button (can be unticked)
- [x] Which open windows a dock shows (all, this virtual desktop's, this screen's) is in its menu too; a window moved to another
  screen by keys, or by a screen plugged in or out, goes to that screen's dock at once

### Magic dungeons (Mazmorras mágicas): programs locked behind a password
Programs encrypted in place, opened only with a password or Windows Hello, for everyone on the PC.
Tried first as a prototype (`prototypes/MagicDungeons`, its README has the results, the Sandbox's
too). Off at first, until it's tried in Windows Sandbox. Decided: locks and passwords belong to the
PC, not to an account; it asks every time, with no grace period; the everyday password is reset with
the master password or the recovery code (or Hello from an administrator account the master password
approved); when Windows locks, locked programs are hidden until their prompt.
- [x] **1. The guard and the vault** (`src/Huma.DungeonGuard`, `src/Huma.DungeonLauncher`,
  `Huma.Core/DungeonProtocol.cs`). The prototype's Sandbox run showed that a guard running as the user
  can neither open programs in Program Files for standard users nor stop other accounts, so it's a
  service as SYSTEM, the only part that touches the programs or their keys. Native code, no packages
  (like the administrator helper), in `Dungeons\` with the launchers' template
  - the vault, the encrypted programs, spare launchers and the list of what's locked are in SYSTEM's
    own folder (`systemprofile\AppData\Local\HUMA\Dungeons`), closed to all but SYSTEM: no user can
    make it first, read the vault to guess passwords offline, or delete an encrypted program (in the
    prototype it sat beside the program, where users could)
  - one pipe for launchers, HDE and its command line; owned by SYSTEM, which is how clients tell it's
    the guard (users can't ask which program a SYSTEM process runs; where they can, that's checked
    too). Who asks is what Windows says: a launcher must be running from the locked program's place;
    locking or setting free needs the password and, from a standard account, a program it could
    change itself; an administrator's account may lock any, elevated or not, so Program Files works
    from HDE's page (Windows' own programs never)
  - wrong passwords make everyone wait: none for three, then 1, 2, 4… up to 30 seconds (since
    the security review: each account waits on its own, up to 15 minutes, and the count survives a
    restart)
  - opening: decrypted by the guard, readable only by those who gave the password (others can't copy
    it, link to it or even start it); the launcher starts it suspended and the guard takes it into a
    job of its own; while open, any other start of it is stopped within some 10 ms, other accounts'
    and administrators' too (checking ten times a second only while something is open: Windows'
    own notice, ETW, comes in batches too late); the launcher put back when the job is empty
  - an update over a launcher, or a deleted launcher, is set right within seconds (the folders are
    watched, and everything looked at every minute); after a crash or restart, all locked again
  - the service isn't installed by the installer, only its files: turning the module on will make it
    (start on demand, every user may start it: `DungeonProtocol.ServiceAccess`), so upgrades can't
    turn it off or on; the installer stops it before changing files and removes it on uninstall
  - checked: unit tests (vault, encryption, crashes at every step, updates, the requests, the
    throttle, stopping starts, watching); in Windows Sandbox as a real service
    (`tools/DungeonsSandbox`, 43 checks): two standard users, a second administrator and an elevated
    one; Program Files opens for standard users now; other accounts' starts stopped in 2–11 ms; an
    update locked 2.5 s after it was copied in; the guard stopped while a program is open
- [x] **2. The prompt and Hello** (`Huma.Core/DungeonPrompt.cs`, `HelloKey.cs`; the guard's
  `Keys.cs`, `UserPrompt.cs`)
  - `Huma.exe --dungeon-ask <program> [--again <seconds>]`: HDE's theme and language, the program's
    icon, the password, the wait after wrong ones counted down; writes the secret line for the
    launcher or the guard, and nothing if cancelled. It starts without HDE's app (no settings read
    but the theme and language)
  - Windows Hello as a key: a Hello key of its own signs a salt the guard keeps per account, and the
    signature (through HKDF) opens a slot of the vault, so the guard never trusts the client's word
    that Hello said yes. An account gets one only with the master password (`Huma.exe
    --dungeon-hello`); reset by Hello only from an administrator's account. WinRT is called by hand
    (raw interfaces, as `MediaSessions` does), not through the 25 MB projection
  - a start while the program is open is held suspended, in a job of its own, and the guard starts
    the prompt as that user, on their desktop (from their own token, never in session 0): the right
    answer lets it go on (and lets that user read it), a wrong one asks again with the wait, cancel
    ends it. A standard user who never gave the password is still refused by Windows, not asked:
    a start they could make, they could hold suspended and read the program out of while asked
  - checked: unit tests (Hello's slot, held starts asked and resumed or ended, reset by Hello only
    for administrators; on this PC, Hello reported as supported, a missing key reported as such);
    Windows Sandbox, 46 checks: ana, bea and the elevated account are asked while it's open, and go
    on with the password or are ended without it; cai refused. Not tried: Hello signing with a
    person at the PC (the Sandbox has no Hello)
- [x] **3. Hiding** locked programs' windows when Windows locks, until their prompt
  (`Huma.Core/DungeonHider.cs`)
  - the guard is told by Windows when a session locks (the service accepts session changes) and, if
    a locked program is open there, starts `Huma.exe --dungeon-hide` as that session's user (once:
    one still running hides everything again itself when Windows locks again)
  - the hider asks the guard what's open in its session (`hidden`: each program and its job's
    processes there) and hides their windows at once, behind the lock screen, new ones too; HDE's
    theme is loaded only after that
  - once Windows is unlocked (its own session state: a UAC prompt isn't a lock), each hidden program
    has its prompt, which stands in for it in the taskbar: Windows Hello at once where allowed, the
    password checked by the guard (`show`, throttled as everything else); Later only puts it away.
    Right, its windows come back in the order they were hidden. A program closed meanwhile is let go
  - only what it is: a program that shows its own windows again, or a tool that shows any window,
    gets past it; windows of programs run as administrator can't be hidden by the user's hider
  - checked: unit tests (started once, what's open told per Windows session, shown only with the
    password and only in its own session; the session's lock state read right). By hand: Windows
    locked with a locked program open
- [x] **4. The settings and the welcome** (`src/Modules/MagicDungeons`, the administrator helper's
  `DungeonsJob.cs`)
  - a module of its own, off at first (Settings → HDE → Modules): only its page and its part of the
    welcome. Locking is the PC's: the guard, the launchers and Huma.exe's prompt work whether the
    module is on or off, and nothing of it runs in the background
  - its page, as things stand (the guard's new `status`: is there a vault, does this account's Hello
    open it): turning it on for this PC, the passwords (each twice, the master one different) and
    then the recovery code alone on the page until it's kept, the locked programs (by name, open
    ones said so; lock one with a file chooser, set one free: the password in HDE's prompt, by Hello
    too), this account's Windows Hello (allowed with the master password, or stopped: its key
    deleted too), changing the everyday password (master password or recovery code; Hello for an
    administrator), and turning it off
  - on and off through the administrator helper (`dungeons-on`, `dungeons-off`; no pipe: they take
    nothing from HDE): the guard made a service from the helper's own install, never a path from
    anyone (start on demand, `DungeonProtocol.ServiceAccess`, a description); an older install's
    pointed at this one. Off is refused while anything is locked (the helper asks the guard itself):
    without the guard nothing locked could be opened
  - the welcome says what it is and that it's set up in its page (Windows asks for an administrator there)
  - checked: unit tests (the page in each state, drawn; the setup rules; only what's there asked
    for; the helper's guard path and its jobs taking nothing more); Windows Sandbox, 54 checks: the
    helper makes the service (its permissions, on demand, again changes nothing), off refused while
    something is locked, and the service gone once nothing is
- [x] **5. Uninstalling sets them free** (the guard's `free-all`, `Huma.exe --dungeon-free-all`)
  - first of all in the uninstall (an installer step that's checked): if anything is locked, HDE's
    prompt names it and asks for the master password, the recovery code or Windows Hello (the
    everyday password isn't enough to undo every lock), and the guard sets each one free as it was
    (a deleted or updated launcher set right first). Open ones are named until they're closed.
    Giving up stops the uninstall before anything is removed: without the guard nothing locked
    could be opened again. If the guard can't be reached, the user may uninstall anyway. Never
    turned on: nothing is asked
  - then, as SYSTEM, the guard's folder in SYSTEM's profile (the vault, its log) is deleted, only
    once nothing is locked. Found from Windows' profile list, not the known folder: as SYSTEM inside
    Windows Installer, that's the installing user's (the Sandbox showed it); the guard finds it the
    same way
  - if they stay locked, Windows Installer says so in its own message (its text for a checked step
    that failed: this is the only one), and HDE stays installed
  - checked: unit tests (nothing asked when nothing is locked; open ones named first; the everyday
    password refused; the recovery code frees all, a deleted launcher too; the vault kept while
    anything is locked; the guard's folder whoever asks); Windows Sandbox with the real installer
    (`tools/DungeonsSandbox/uninstall.sh`, 19 checks, the prompt answered through UI Automation):
    giving up stops the uninstall (1603, HDE still there, both programs locked), the everyday
    password refused, the master password frees both (one in Program Files) byte for byte and the
    uninstall goes on, then no service, no HDE, no vault. The guard's own Sandbox again: 54 checks
- Still to settle: Windows Sandbox again with UAC on; the module's own steps by hand in HDE (only
  drawn in tests so far); a silent uninstall still shows the prompt (nobody there to answer it
  waits)

### After 0.37.0: third optimization pass
- [x] Measured in Windows Sandbox (`tools/MemorySandbox/measure.sh`: Release, self-contained,
  ReadyToRun, one screen 2736×1111, a standard user, the Gardens question answered Yes). The
  modules on at first, then every module:

  | | Modules on at first | Every module |
  |---|---|---|
  | Working set 8 s after start | 168 MB | (started earlier) |
  | Idle, after the trim at 20 s: working set / private | 22 / 56 MB | 23 / 53 MB |
  | Idle, 90 s in | 35 MB | 34 MB |
  | Threads / handles, idle | 33 / 917 | 27 / 805 |
  | Processor time over a minute idle | 125 ms | 141 ms |
  | Watchdog: working set / private | 6–16 / 9 MB | 6 / 9 MB |
  | From the start to ready | (waits for the question) | 1.06 s |

  Idle processor time is mostly the clock's tick on the UI thread; every other timer already
  runs only when there's something to do
- [x] Starting faster: the tray icon is added in the background, retried every 2 s up to 5 times,
  instead of waiting on the taskbar (Windows waits up to about half a second, then fails, when the
  taskbar is busy or not yet there: the Sandbox's always was); modules load one by one, so a helper
  process such as Gardens' watchdog stops at its own module instead of loading them all (about
  160 ms each time it starts). From the start to ready with every module: 1.06 s, was 1.14–1.26
- [x] `HUMA_TIMINGS=1` writes the time to each step of starting (and each module's start) to the log
- [x] The splash stepped aside for HDE's own windows: the Gardens question at first run was hidden
  under it, with nothing to click
- [x] Exiting HDE with the Gardens setup wizard open no longer crashes (it tried to open the first
  garden's window while closing; the next start makes it as usual)

### After 0.37.1: security review
- [x] Magic dungeons' guard follows no link: every change in a locked program's folder (a folder its
  user can write) is made relative to a handle on the folder, whose real path is checked, and refuses
  junctions, symbolic links and hard links in it, so a link can't turn the guard's SYSTEM rights on
  another file. The guard also takes Windows' redirection-trust mitigation
- [x] Only an administrator can set the guard up (anyone could make the vault first), passwords need
  8 characters, and wrong passwords are counted per account, kept across restarts: none for three,
  then 1, 2, 4… up to 15 minutes
- [x] A locked program's prompt takes the everyday password or Hello, never the master password, and
  the setup page says never to type the master password in someone else's account. (Still to do,
  bigger: the prompt on the secure desktop, as Windows' own consent prompt is)
- [x] Notification links: Office's, Windows setup's and directories' addresses are refused too
- [x] The updater takes a signed installer only if it is HDE's own (its UpgradeCode and maker), not
  just signed by a certificate that signs many projects

### After 0.37.8: the mixer, and new icons
- [x] **A volume mixer as complete as EarTrumpet's**, in the volume widget: every device with its apps, a
  program's streams as one line, loudness meters, each app's own output device, calls' device apart,
  middle click to mute, and commands (`AudioMixer.cs`, `AudioRouting.cs`, `MixerView.cs`). Choosing
  a device no longer takes calls away from the one they were given
  - apps' devices go through the class Windows' settings use (`Windows.Media.Internal.AudioPolicyConfig`),
    which isn't documented: where it's missing, the button isn't there
  - checked on a real PC: a player's sound moves while it plays, and back; Windows' old sound calls
    (`PlaySound`) stay on the device they started on
- [x] Icons of programs already running (EarTrumpet) come to the notification area
- [x] Flyouts open right above their dock, and windows get the space, also with a Windows taskbar set to
  hide by itself (Explorer may keep its band clear all the same)
- [x] No new desktop item is missed: the shared desktop, what came while HDE wasn't running, and a look
  every two minutes for what Windows didn't tell

### After 0.37.9
- [x] The space for windows follows a dock that grows or shrinks (its first open window came), also where
  Explorer leaves the area as it was; docks with the same icon size are equally thick whatever is on them
- [x] **Now playing has its buttons on docks**: back, pause and skip beside the title, the middle button
  pauses, and its flyout seeks, shuffles and repeats, where the app lets it
- [x] The phone's flyout has a tab each for messages, calls, notifications and what's recent, which keeps
  its size from one to another

### v1.0: release
- [ ] Every item of both plans above is done, and the memory budgets hold
- [ ] **Code signing:** free, no Store (decided 2026-12-15). The free signing for open source
  that was tried refused HDE (2026-12-24), so the release workflow
  (`.github/workflows/release.yml`) makes the installer unsigned; OSSign is still to try.
  Meanwhile HDE goes out through winget, unsigned. Signing also covers Huma.exe and the installer (no SmartScreen warning,
  and the only way past Smart App Control), and allows the Windows 11 right-click menu entries from
  v0.16 (a signed sparse package with an `IExplorerCommand`). Paid ones turned down: Azure Artifact
  Signing (and individuals only in the US or Canada), Certum, the Microsoft Store
  - [x] Without it, the Command Palette extension installs without developer mode: the installer
    carries it as an unsigned package (made by makeappx in `installer/build.ps1`), and HDE signs
    it on the PC when it's installed (`ExtensionSigning.cs`): a certificate made in memory for that
    one package (RSA, code signing only, not a CA), the package signed with `SignerSignEx2` (Windows
    PowerShell's `Set-AuthenticodeSignature` can't sign packages), the certificate trusted in the
    machine's Trusted People (one permission prompt; the user's own store isn't enough: checked,
    0x800B0109), its key thrown away. A signed `Huma.CommandPalette.msix`, once there is one,
    and developer mode's loose files still come first. Uninstalling removes the certificates
    - checked: unit tests (the certificate, the manifest's publisher, the installer's clean-up);
      signing a real package with a key only in memory works. Live, through HDE's own code with the
      installer's package: one permission prompt, the certificate trusted (no key anywhere, none in
      the user's store), the extension installed and healthy, the temporary copy deleted; then
      removed again
  - Smart App Control can't be helped this way: it only takes certificates of authorities in
    Microsoft's Trusted Root Program, or what Microsoft's cloud already knows; one trusted on the
    PC doesn't count, and it allows no exceptions. Only real signing helps there
  - The same way (signed on the PC) would also work for the other things waiting for signing:
    a sparse package for the Windows 11 right-click menu and for package identity, and `uiAccess`
    (that one needs the certificate as a root on the PC, and a small helper program in Program Files)
- [x] **Themes after earlier Windows and Macs**: Windows 3.1, 95, XP, Vista, 7, 8 and 10, Mac System 7, Mac OS 9,
  Mac OS X and macOS, with two new decors (Classic, Glossy) and a frame of their own for HDE's windows
- [x] **The network through one door** (`NetworkAccess.cs`): the computers each use may ask, checked on
  every request and redirect; every other way .NET and WPF have is shut, and WPF's usage events are off
  - checked: unit tests (a listening socket hears nothing from WPF's pictures, dictionaries, colour
    profiles and fonts, nor from another `HttpClient`)
- [ ] With signing: `uiAccess` so the radial menu and docks also work over programs running as
  administrator, and package identity where Windows needs it (calendar events, if v0.27 couldn't)

### Not planned
- Fences for Business (central deployment, locked layouts, license management) and touch "flick"
  gestures
- From other organizers: a wallpaper gallery to download from (HDE's desktop has pages' own
  wallpapers, v0.31, from your pictures), AI chat and taskbar themes (iTop Easy Desktop), a
  whole-disk index and timeline (Deskora), a drag basket summoned by shaking the mouse (Tokri), and
  password-locked boxes (they would need real file encryption to be honest about privacy)

## Robustness
- [ ] More languages (see v0.15)
- [ ] **More languages** (Fences has 11: Dutch, French, German, Korean, Polish, Portuguese,
  Russian, Simplified and Traditional Chinese besides English and Spanish)
- [ ] **ARM64 build** and installer
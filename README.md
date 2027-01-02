# HUMA Desktop Environment (HDE)

A desktop environment for Windows, built from modules that each do one thing and cost nothing
when turned off, with one settings window for all of them. See [ROADMAP.md](ROADMAP.md) for
what's coming (HDE's own desktop, a desktop without Explorer). Its modules so far are
**Gardens** (gardens on the desktop), **Magic docks** (bars on the screen's edges), **Magic start** (a Start menu of the installed apps), **Magic wheel** (a ring of actions around the
pointer), **Magic snap** (windows to halves, thirds and quarters), **Spells** (signs drawn with the
mouse, touchpad swipes, screen corners), **Magic desktops** (desktop names and apps that open on a
desktop), **Magic sets** (apps opened together in their places) and **Magic tabs** (windows of
different programs as tabs of one window; off until turned on); turn any of them on or off in Settings → *HDE*.

While HDE starts, a **splash screen** in your theme shows how far it has got: each module's icon lights up
as it starts, with a bar and the module's name (Settings → *HDE* → *When HDE starts* turns it off).

The first time HDE starts, a **welcome** sets up all of HDE, its steps listed down the side: what
HDE is, its look (a theme and light or dark, shown at once), the modules to use (the desktop's and
the magic ones), an offer to install PowerToys if it isn't (optional), then a page for each module chosen with its main choices: a garden for each kind
of thing on your desktop, the search, magic look, the Windows key and Start's style, the
first dock (its edge and place on it, length, icon size, whether it hides by itself and whether it takes
the place of Windows' taskbar; the dock follows as you choose), quick settings (try it, and
its button on the dock), the
virtual desktops' names (and their widget on the dock, beside the start button), reopening the last session's apps, the magic wheel's mouse button, magic
snap, the mouse spells and their trail (try it), magic tabs. A module that starts off is asked too
when ticked. It ends with what will happen and whether HDE starts with Windows. Nothing changes
until you finish; skipped, HDE keeps its defaults (one dock, one empty garden).

## Gardens

Organize your Windows desktop icons into **gardens**: labeled, translucent areas that keep
related icons together.

The interface is available in **English** and **Spanish**. It follows your Windows display
language by default; change it from the tray menu → *Language / Idioma*.

### Features

| Feature | How to use it |
|---|---|
| **Setup wizard** | The first time Gardens starts (as part of HDE's welcome, the very first time HDE starts), it looks at your desktop and offers a garden for each kind of item there: folders, apps and shortcuts, web links, documents, images, music and videos, archives and installers, other files, and Windows' own icons (This PC, the Recycle Bin, your user folder…), so none is left without one. Kinds with nothing on your desktop aren't created. Rename or untick any of them; the gardens (with the one for new items) are laid out side by side, none over another, and filled, and (optionally) rules keep sorting new items into them. Run it again any time (tray → *Setup wizard…*, Settings → *General*, or `Huma.exe --setup`): it can add gardens just for the icons not in one yet, or start over and replace your gardens (your current layout is saved as a snapshot first). In the welcome, its page also offers to switch off Windows' *Auto arrange icons* and *Align icons to grid* when they're on, since they move icons out of their gardens. |
| **Gardens** | Tray icon → *New garden*. Drag the title bar to move it and drag any side or corner to resize it (the pointer changes where you can). Right-click the title for options. |
| **Draw a garden** | Right-drag on empty desktop space (by default) to draw a new garden. Icons inside the area you draw join it. Press Esc while drawing to cancel. A plain right-click still opens the normal desktop menu. Button, keys and cancel key: Settings → *Shortcuts*. |
| **Put icons in a garden** | Drag desktop icons into the garden. Files dropped from Explorer land on the desktop inside the garden too. |
| **Take icons out** | Drag them out of the garden onto the desktop. |
| **Move between gardens** | Drag an icon from one garden to another. Drag within a garden to reorder. |
| **HDE's own desktop** | Settings → *General* → *Desktop* → *The desktop's items*. **Drawn by HDE** (the default for new settings): Explorer's desktop icons are switched off and HDE draws every item, in the gardens (each in the *Drawn* style) and outside them, on a grid of Explorer's cell size. Nothing is moved off screen, so pages switch at once. Click selects (Ctrl adds) and so does a rectangle dragged on empty desktop, double-click opens, right-click gives the normal Windows menu, the keyboard works as on Explorer's desktop (arrows, typing a name, Enter, Delete, F2, Ctrl+A / C / X / V / Z, Shift+F10), screen readers read the items, and items drag into gardens, folders and programs, or anywhere on the desktop (they take the nearest free cell); dropped on a folder item they go into it, on the Recycle Bin they're recycled. **Each page can have its own wallpaper** (Settings → *General* → *Pages*), on every screen; blurred and Mica gardens show it too. Items keep their places; a garden moved over one moves it aside only while it's there. When HDE closes (or Windows signs out, or HDE crashes: the watchdog) Explorer's icons come back, in the places HDE showed them. If Windows keeps showing its own icons anyway (some Windows builds do), HDE switches to Explorer's icons by itself and says so. **Explorer's own icons** (settings from before v0.31 keep it): the gardens move your real icons into place, as below. |
| **Real icons** | With *Explorer's own icons*, icons in a garden are your normal desktop icons. Open, rename, right-click menus (Explorer, Directory Opus, …), multi-select: it all works as usual. |
| **Folder portals** | Tray → *New folder portal…* shows a live view of any folder. Double-click the title to roll it up; hover to peek. Drop files on a portal to move them into its folder (copy if it's on another drive; hold Ctrl to copy, Shift to move, like Explorer). Drop on a folder inside the portal to put them there. **Browse inside it**: double-click a folder to open it right in the portal (the title shows where you are; Back and Up in the title bar, or the mouse's Back button), and each folder remembers its own view, icon size and column widths. The **search button** in the title bar filters what the portal shows as you type (Enter opens the first match, Esc clears it). Right-click → *Browsing* to open folders in File Explorer instead, or to go back to the portal's folder when the mouse leaves. |
| **Widget gardens** | Tray → *New widget garden* (or Settings → *Gardens*): a garden of HDE's widgets (see *Widgets* below) instead of icons, with the garden's look, title, pages and moving. Right-click it to add widgets and choose their size; right-click a widget for its options, to move it among the others or to remove it. |
| **Roll up** | Double-click a garden's title (or right-click → *Roll up*) to fold it to its title bar; hover over the title to peek at its icons (or click it: Settings → *Shortcuts* → *Clicking a rolled-up garden's title opens it for a look*). Works for standard gardens and portals. Right-click → *Roll up when docked to a screen edge*: a garden snapped against the edge of the screen stays rolled up and opens while the mouse is over it. |
| **Scrolling gardens** | Right-click a garden → *When icons don't fit* → *Scroll* keeps its size instead of growing. Scroll with the mouse wheel over the garden (it glides from row to row) or drag its scrollbar. The scrollbar only shows while the mouse is over the garden (Settings → *General* to keep it always visible). |
| **Appearance** | Right-click a garden → *Appearance*: color (*Automatic* follows the light/dark theme), background opacity, **blurred background** (the wallpaper, frosted), and the **title**: font, size, bold, alignment, **title bar opacity** (automatic, or anything from fully transparent, just the text, to solid), an icon (any picture, or any file's icon), or *Hide title* (a thin grip that shows the title on hover). **Copy style** / **Paste style** (garden menu or Settings) gives other gardens the same look. |
| **Looks and privacy** | Right-click a garden → *Appearance*: **Mica material** (a soft, calm version of the blurred background; the opacity sets its strength), **Corners** (square to extra rounded), **Fade until hovered** (its icons, or the whole garden, sink into the wallpaper until the mouse comes over it), **Hide icon names until hovered** and **Blur the title until hovered**. Settings → *General* → *Icon looks and privacy*: **tint** desktop icons one color (a preset, the wallpaper's own color, or *Pick from the screen…*) for all icons, those in gardens or the loose ones; fade loose icons and hide their names until the mouse is over them; hide shortcut arrows and sync badges on icons in gardens; show everything while the desktop is in use. |
| **Picture background** | Settings → *Gardens* → *Picture* → *Choose…*: any picture as the garden's background, filled, fitted, tiled or centered. The garden's opacity sets how strongly it shows. Gardens keeps its own copy, so moving or deleting the original doesn't matter; *Copy style* takes it along. |
| **Colored labels** | Right-click an item in a garden → *Label* (red, orange, yellow, green, blue, purple, gray). Drawn gardens and portals color the item's background; real desktop icons in a garden get the color under their spot. Also on desktop icons in Windows' own menu (*Show more options* on Windows 11), and from a rule (*Then label it*). Sort a garden by label, or type a color's name in search to find what has it. |
| **Exact position and size** | Settings → *Gardens* → *Position and size*: the screen, and left, top, width and height in pixels. Press Enter (or leave the box) to apply. |
| **Gardens that show only sometimes** | Settings → *Gardens* → *When it shows*: only on some **virtual desktops** (Win+Tab), and/or only on some **days and hours** (a work garden from 9:00 to 17:00 on weekdays, say). Outside them the garden is put away like one on another page. |
| **New on the desktop** | Right-click a garden → *New items land here* (or Settings → *Gardens*, or the setup wizard): new downloads and files go there first and stay for a week (1 to 30 days), then go where the rules send them, or back onto the desktop. One per page. Nothing new is missed: also what installers put on the desktop every user shares, and what came while HDE wasn't running (sorted when it starts); downloads wait until they're finished. |
| **Settings window** | Tray → *Desktop settings…* (or *Settings…* in a garden's menu, or start HDE again while it's running, e.g. from the Start menu): every option in one place, including everything in the right-click menus. The *Gardens* tab edits each garden (look, title, icon style, tabs, page, sorting); *General* also has show/hide, search, peek, the setup wizard, layout snapshots and display layouts. Changes apply as you make them. |
| **Icon style** | Right-click a garden → *Icon style*. *Desktop icons* are your real icons at Explorer's size. *Drawn by Gardens* gives that garden its own icon size, labels and list/details view: the real icons wait off screen (parked, see below) while the garden draws them. Double-click opens, right-click shows the normal Windows menu (plus *Remove from garden*), drag icons in, or drag them out onto the desktop. |
| **Item views** | Portals and drawn gardens: *Appearance* → *View* (icons, list, details), *Icon size* and *Labels* (show or hide names, up to 1–3 lines). **Thumbnails** (*Appearance* → *Thumbnails*, on by default): pictures, videos and documents show what's in them, as on the desktop, at icon sizes of 48 and up. |
| **Magic look** | Select an item and press **Space** to preview it: pictures, videos, music, text and code (web pages too, as text: showing them would fetch what they link to), fonts, and anything File Explorer's preview pane can show (PDF, Office…); for files from the internet, after you unblock them (right-click → Properties → Unblock). The arrow keys go to the next or previous item; Space or Esc closes it. Works in drawn gardens, portals, peek, on real desktop icons, and in the search window with **Ctrl+Space**. Also in the item's right-click menu (*Magic look*). It's HDE's own, not a module's: its key and what shows it are in Settings → *HDE* → *Magic look*. With [PowerToys](https://github.com/microsoft/PowerToys) installed, **PowerToys Peek** can do the previews instead (the same place). |
| **Lock** | Right-click → *Lock position and size*. A locked garden can't be moved or resized, and scrolls instead of growing. |
| **Snapping** | Gardens snap to screen edges and to each other while you move or resize them; a grid is optional. Tray → *Snap gardens*. Hold **Alt** (or the keys you choose) to move freely. |
| **Desktop elements, not windows** | Windows Snap never touches a garden: dragging one to a screen edge or corner, Win+arrow keys, Snap Layouts and other programs can't maximize, minimize, move or resize it. Gardens only move when you move them, and their title bar always stays on screen. |
| **Theme** | One theme for all of HDE: gardens, docks, widgets and their flyouts, menus, dialogs and settings. HDE's settings → *Appearance*: start from a theme (HDE, Like Windows, Graphite, Midnight, Paper, BeOS style, or one after an earlier system: Windows 3.1, 95, XP, Vista, 7, 8 and 10, Mac System 7, Mac OS 9, Mac OS X and today's macOS), then change anything: light, dark or as Windows; the accent (the theme's or Windows'); the font and its size; four corner sizes (buttons and tabs, menus, docks and desktop widgets, gardens); how **controls and menus** are drawn: *Modern* (HDE's own), *Fluent (Windows 11)* (Microsoft's Fluent controls in the theme's colors: an accent pill on the chosen page or item, an accent line under the box being typed in, the default button in the accent, thin scroll bars that widen when pointed at; the *Like Windows* theme wears it), *Classic* (the raised and sunk grey of Windows 3.1 and 95 and of Mac OS 9, or the flat black and white of System 7), *Glossy* (the rounded, shiny buttons and bars of Windows XP, Vista and 7 and Mac OS X) or *BeOS and Haiku* (raised gradient buttons, sunk boxes with a cross, block slider thumbs, scroll bars with arrow buttons, square grey menus with etched separators; HDE's own windows trade Windows' title bar for Haiku's yellow tab, as wide as the title, with its close and zoom boxes, in a bevelled frame); the **frame of HDE's windows** (the one that goes with the theme, Windows' own, or any of those systems': its title bar, its edges, and its buttons where that system had them); **title bars** of HDE's windows only, or of other apps too (the window in front in the tab color, the others grey, square corners, through the colors Windows lets any app's frame take; back to Windows' own when turned off or HDE ends), or **Haiku tabs on other apps' windows** (experimental: windows whose title bar Windows draws trade it for a Haiku tab on their top left; drag it to move the window, its boxes or a double-click close and zoom it, right-click for *Minimize* and *No tab for this app*; a zoomed window has its own title bar back while it fills the screen; apps that draw their own title bar or stay on top keep theirs, and so do apps run as administrator unless *Tabs for windows run as administrator too…* starts HDE's helper for those (see Groups' limits). Nothing is put into the other app: a watchdog process gives every window its title bar back if HDE ends without doing it, even when it's killed); bevelled edges (panels and buttons raised, boxes sunk) and garden titles as tabs; and all 22 colors (including the progress programs show on dock icons), each with a light and a dark value: any color, from a color picker (hue, saturation and brightness, opacity, a hex code, from the screen, recent colors and the theme's own), or typed. Everything changes at once, as you go. Themes save to and load from `.humatheme` files. Gardens and docks set to *Automatic* follow the theme; ones with their own colors, font or corners keep them, and *Make everything follow the theme* puts them all back. The tray's *Theme* menu still switches light and dark. Text on each garden picks the color that reads best on it. |
| **Desktop icon size** | Tray → *Desktop icon size* (small, medium, large). This is Explorer's own setting, so it applies to every desktop icon; for one garden only, use the *Drawn by Gardens* icon style. **Ctrl + mouse wheel** over the desktop or a garden changes it too (over a drawn garden, only that garden's icons). Settings → *General* also sets the **icon spacing** (across and down), Windows' own setting. |
| **Icons move out of the way** | Move, resize or create a garden over loose icons and they are moved to the nearest free spot, so nothing hides behind a garden. Tray → *Move icons out of a garden's way* turns it off. |
| **Quick-hide** | **Ctrl + double-click** empty desktop space (by default) to hide or show all gardens and icons. Any button, click or double-click, and any keys can be set in Settings → *Shortcuts*, plus an optional keyboard shortcut. When the gesture isn't a plain left double-click, Gardens swallows its clicks so other desktop tools don't also react. Settings → *General* → *Quick-hide and peek*: leave loose icons on the desktop (hide only the gardens and their icons), or **hide everything whenever the desktop isn't in use** (click the desktop to see it again). **Exceptions** (`*.website; Recycle Bin`) stay visible while everything else is hidden, and the hidden loose icons come back to their own spots. |
| **Sorting rules** | Settings → *Rules* (or right-click a garden → *Auto-sort rules…*). A rule sends new desktop items into a garden (optionally a specific tab) when all its conditions match: files or folders, extensions, name wildcards (`invoice*;*receipt*`), a regular expression, a size range, modified in the last N days or more than N days ago, **exact names**, and **what a shortcut points to** (`.lnk`, `.url`, `.website`: the program, file or address, e.g. `steam://*` for every Steam game). Rules are tried from the top, so their order is their priority. *Apply sorting rules now* sorts what's already on the desktop. **From an icon**: right-click an item in a drawn garden, or a desktop icon (*Show more options* on Windows 11) → *Always put files like this in a garden…* to make a rule for its type, what it opens or its exact name, and sort the matching items right away. |
| **Tabs** | Right-click → *New tab*: a dock holds several sets of items, switched from folder tabs on its side away from the screen's edge. Each tab can have its own color (right-click it → *Color*), which the dock takes while it's shown. Drag a tab to reorder it or onto another dock. Deleting a tab with items asks whether they go with it or move to another tab (or the tab stays). |
| **Desktop pages** | Tray → *Desktop pages* → *New page…*, then right-click a garden → *Move to page*. Each garden lives on one page; loose desktop icons show on all of them. Switch pages with the mouse wheel or a sideways touchpad swipe on empty desktop, **Win+Alt+PageDown / PageUp**, or the tray. |
| **Peek** | **Win+Alt+Space** brings the current page's gardens above all your windows. Use the icons right there (they're drawn by the garden while peeking); press the shortcut again, Esc, or click elsewhere to put them back. Also in the tray menu, and as an optional **Peek button on the taskbar** (Settings → *General*). The windows behind can be **dimmed or blurred** while peeking (Settings → *General* → *Behind the gardens while peeking*). |
| **Search** | **Win+Alt+J** (or tray → *Search gardens…*) finds anything in any garden, tab, page or portal. Enter opens it; Alt+Enter shows it in its garden (switching page and tab, opening or scrolling the garden, and selecting the icon); Ctrl+Space previews it. **Type on the desktop to search** (Settings → *Shortcuts*, off by default): with the desktop in front, just start typing. With PowerToys installed, the search can be its **Command Palette** instead: Settings → *General* → *Garden search* installs the Gardens extension for it, and then the same shortcut opens the palette on your gardens (thumbnails, *Show in its garden*, magic look, copy path). No PowerToys yet? *Install PowerToys…* there (or in the setup wizard) gets it. |
| **Shortcuts** | Every shortcut and mouse gesture can be changed in Settings → *Shortcuts* (tray → *Shortcuts…*): the keyboard shortcuts that work everywhere (peek, search, pages, show/hide, new garden, settings), the end-peek key, the search box keys, the desktop mouse gestures and their buttons, the wheel, the keys held while moving or dropping, and what double-clicking a title or tab does. Click a box and press the keys; Gardens warns when another app already has a shortcut, when two shortcuts are the same, or when two mouse gestures clash. *Reset all shortcuts* puts them back. |
| **Sorting** | Right-click a garden → *Sort icons* (name, type, extension, size, date modified, date created, **label**, or **times opened**: Gardens counts what you open from gardens, peek and search), and *Reverse order*; or the same buttons in Settings → *Gardens*. |
| **Layout snapshots** | Tray → *Layout snapshots* (or Settings → *General*) saves and restores the whole layout. |
| **Automatic backups** | Every day you use it, Gardens keeps a copy of all its settings (gardens, rules, pages and preferences); the last 7 are kept. Settings → *General* → *Automatic backups* restores one (the current gardens are saved as a layout snapshot first, so it can be undone). If the settings file is ever damaged, Gardens keeps it aside and starts from the newest backup instead of an empty desktop. |
| **Multi-monitor layouts** | Gardens remember their position separately for every display setup (which monitors, resolution, scaling). Plug in or remove a monitor and each garden goes back to where you left it in that setup. A setup it hasn't seen before keeps the same relative spot, or moves to the primary monitor if its monitor is gone. Tray → *Display layouts*. **Swap screens** (tray → *Display layouts*, or Settings → *General*) moves every garden and loose icon from one monitor to another, or swaps two. |
| **Desktop right-click menu** | *Configure Gardens* on the desktop's own right-click menu opens the settings, and desktop icons get *Always put files like this in a garden…* and *Label*. On Windows 11 both are under *Show more options*. Settings → *General* turns them off. |
| **Debug package** | Tray → *Create a debug package…* (or Settings → *General*) puts a zip on your desktop with HDE's log, its settings, what it sees of the desktop and screens, and the Windows version, to attach to a bug report. Nothing is sent anywhere. |
| **Start with Windows** | Tray → *Start with Windows*. |
| **All shortcuts in one place** | HDE's settings → *Shortcuts* lists every module's keyboard shortcuts that work everywhere (the gardens', Start's, the magic wheel's): click a box and press the keys, or *Clear* one. It points out two shortcuts with the same keys, in any modules, keys another program already has, and keys PowerToys uses (the shortcuts of its modules that are on, FancyZones' among them, the Command Palette's and Keyboard Manager's remapped ones), which Windows can't report because PowerToys catches them itself. Mouse gestures and keys inside a module's own windows stay on that module's page. |
| **Tray icon** | HDE has one icon in the notification area, whichever modules are on. Its menu has the gardens' items (when Gardens is on), then *HDE settings…*, *Start with Windows* and *Exit HDE*. Double-click it to open the settings. |

### How it works

A garden never hides anything. Its icons stay ordinary desktop icons; Gardens only
**positions** them inside the garden, through Explorer's documented desktop folder view
(`IFolderView`). Each garden has two layers:

- a **backdrop** (the colored panel) drawn *behind* the icons, between them and the wallpaper;
- the **chrome** (title bar and frame) above them. Its body is see-through and click-through,
  so the mouse goes straight to the real icons.

Membership follows the icons: an icon you drop inside a garden joins it, one you drag out
leaves it. Gardens grow taller automatically when their icons don't fit.

Gardens doesn't keep re-reading every icon. It listens for the change events Explorer's
desktop icon list raises (icons added, removed, moved, renamed) and for mouse releases on the
desktop, then takes one look. A slow poll every few seconds is only a safety net.

Icons a garden isn't showing right now (it's rolled up, they're scrolled out of view, or the
garden draws them itself) are **parked**: moved to a fixed spot far below every monitor. They're still ordinary desktop
icons; nobody can see them there.

**Crash-safe:** no file is ever hidden or moved. If Gardens stops, your icons are normal desktop
icons. Parked icons are always brought back into view:

- when Gardens exits (tray → *Exit HDE*);
- by a small **watchdog** process (`Huma.exe --watchdog`) if Gardens crashes or is killed;
- at the next start, which also brings back any icon it finds at the parking spot.

When Windows signs out or shuts down, Gardens brings parked icons back (and switches quick-hidden
icons back on) before Explorer saves the desktop layout. If quick-hide had the desktop icons
switched off when Gardens died, the watchdog or the next start switches them back on (you can
also do it by hand: desktop right-click → View → Show desktop icons). Only if Gardens and the
watchdog are both stopped at once (a power cut) do parked icons wait for Gardens to start again.

**Blurred backgrounds** can't use Windows' own acrylic effect: a standard garden is drawn behind
the desktop icons, where that effect doesn't reach. Gardens blurs the wallpaper itself, read per
monitor with its fit mode (fill, fit, stretch, tile, center, span), and repaints when it changes.

**Tint, fade and privacy on real icons**: Explorer draws the desktop icons and has no way to
recolor or fade them, so Gardens paints over the ones it changes with a click-through window just
above the desktop (the "icon veil"): a recolored copy of the icon, or a patch of what is behind it
(the wallpaper, or the garden's background). It asks Explorer where each icon's picture and name
are, so the copy lands on the exact pixels. While an icon is selected or the mouse is over it,
Explorer's highlight shows around the copy rather than through it.

Requirements on the desktop: **Auto arrange icons** and **Align icons to grid** must be off
(desktop right-click → View). Gardens offers to turn them off on first start, and shows a
warning in the tray menu while Auto arrange is on.

## Magic docks

Bars of programs, files, folders and actions on any edge of any screen (Settings → *Magic docks* →
*Add a dock…*, or right-click a dock): it asks where, and the new dock starts with the last one's
look, empty (no items, tabs or open apps). A new install starts with one laid out as a taskbar: the start button, the open
programs, the notification area and a clock. To remove a dock: right-click it → *Remove this dock…* (it
asks first), or its button in the settings. On a full dock, right-click an item → *This dock*.

| Feature | How to use it |
|---|---|
| **Items** | Drop files, folders or programs on a dock to add them where you drop them; right-click it to add a program or file, an action (open, run, press keys, or a command of a HDE module, made in the action editor), a separator, a start button (it opens HDE's Start, or Windows' while the Start module is off) or the taskbar's *Search*, *Task view*, *Widgets* and *Show desktop* buttons. Drag items along the dock to reorder them, or onto another dock (a line shows where they go). Files dropped on a program open with it. A dock longer than its edge shrinks its items to fit. |
| **Rearranging** | Right-click a dock, an item or a widget → *Rearrange the items*: they unlock, each with an outline, and don't open; drag one and the others make room as it goes. *Done* (beside the dock) or Esc finishes; Esc with an item held puts it back. Or in Settings → *Magic docks* → the dock → *Items*: a list to drag up and down (or with its arrows), with the dock in front, following as you drag. |
| **Folders** | A folder opens as a window, or (right-click → *Show as*) as a stack of its newest items or a grid you can browse into. |
| **Tabs** | Right-click → *New tab*: a dock holds several sets of items, switched from folder tabs along its side away from the screen's edge. Drag a tab to reorder it or onto another dock; rename or delete it from its menu. |
| **Open windows** | Like a taskbar (right-click a dock → *Open windows*, or its settings): the windows open, after the dock's items (before a notification area at its end), grouped by app with the app's icon and a mark per window. Click to bring an app's window forward, again for its next one; click the one in front to minimize it. Rest the pointer on it for live previews of its windows (click one to bring it forward, ✕ or middle-click to close it); middle-click the app for a new window; right-click for its windows, each with its own menu (restore, move, minimize, maximize, close). A window asking for attention turns its app amber until you look at it. Pinned programs show their open windows the same way, and bring them forward instead of starting another; drag an open app among the items to pin it. Each dock shows all of them, or only this virtual desktop's, this screen's, or both, and follows them as they move from screen to screen; one button per app, or one per window. As on the taskbar: Shift+click starts another window, Ctrl+Shift+click runs as administrator, Shift+right-click restores, minimizes or closes all of an app's windows, and something dragged onto an app's button brings its window forward to drop it there. An app's menu starts with its recent files, when it keeps them where Windows can read them, then its own jump-list categories and tasks (a browser's *New private window*, an app's pinned items), as the taskbar shows them. Settings → *Show programs' progress and badges* (on at first) draws downloads' and copies' progress and apps' badges on their buttons, and the buttons programs put under their previews (a player's previous, play, next) in the docks' previews (HDE receives them in Explorer's place and passes them on to its taskbar). |
| **Notification area** | Right-click a dock → *Add a taskbar button* → *Notification area*: programs' tray icons on the dock, in rows, with the rest behind an arrow (the overflow). Click, double-click, right-click and hover as on the taskbar (programs show their own menus and popups). As on Windows' taskbar, new icons start behind the arrow and you choose which are always shown: drag an icon from behind the arrow onto the dock (dragging onto the arrow opens it), drag it back to hide it, or along the dock to reorder. Shift+right-click an icon does the same and can hide it from docks altogether; Settings → *Magic docks* → *Notification area* lists them all. Explorer's taskbar keeps every icon too. |
| **Moving it** | Right-click a dock → *Can be dragged* (or Settings → *Magic docks* → *Moving it*; off at first): a grip shows at its start. Drag it, or any empty part of the dock: near an edge of any screen, a rectangle shows where it stays, anywhere along the edge (the middle and the ends attract it); let go elsewhere and it **floats** there, in a row or a column as it was. Esc puts it back. Settings → *Place* also has the four edges and the two ways to float. |
| **Like a taskbar** | Right-click a dock → *Fill the edge, like a taskbar* (or Settings → *Length*): from end to end of its edge, square, its items from the start and the notification area, with what follows it, at the far end. |
| **In front while held** | Hold **Win+Alt+C** (change it in Settings → *Shortcuts*): every dock comes in front of everything, hidden ones and those below windows too, until you let go. |
| **How it stays** | Above windows, above windows keeping its edge clear (maximized windows stop at it, as at the taskbar), hidden at the edge until the pointer reaches it, or below windows on the desktop. A floating dock has no edge to keep clear or to hide at, so it stays above windows or below them. *With a full-screen program* says whether the dock stays in front of a game or a video or steps behind it, on its own screen only. Gardens are always under docks, also while peeking. It never takes the focus, so keys an item sends go to your window. |
| **Instead of the taskbar** | Settings → *Magic docks* → a dock → *Windows taskbar* → *Hide it on every screen while this dock shows* (off by default): while the dock shows, Windows' taskbar is hidden on every screen (with more than one, Windows has one on each) and its space goes to windows. Your taskbar settings don't change (not even auto-hide), and the taskbar comes back when HDE stops, even if it's stopped abruptly or crashes. Meanwhile the taskbar's shortcuts go to the dock: **Win+1…Win+0** open or bring forward its apps (Shift: another window), **Win+T** puts the keyboard on its buttons (arrows, Enter, the menu key; Esc gives it back) and **Win+B** on its notification area. The Windows key alone opens HDE's Start (see *Magic start* below), and in programs run as administrator the shortcuts stay Windows'. It works on any Windows build: HDE keeps hiding a taskbar that comes back, and one that still shows is made see-through, with clicks going through it, until the dock lets it go. |
| **Look** | Position on the edge, length, icon size (any from 8 to 128 pixels, with a slider or typed), zoom under the pointer (the icon grows out of the dock, over everything around it), labels (under the icons, or beside them, a row each, on a dock at the left or right), opacity and corners, per dock. Colors for the background, the outline, the text and each tab: from a palette or any color from the color picker (which also takes one from the screen or as typed). *Automatic* follows light and dark; text stays readable on any color. |
| **A Deskbar** | Settings → *Magic docks* → *Make a Deskbar*: a dock laid out as BeOS's Deskbar, upright at the top right: Start on top (with the BeOS and Haiku or the Classic decor it opens as a cascading menu), the clock, then the open apps, a row each with its name. |
| **Where it shows** | Its screen, and (like gardens) only on some desktop pages or some virtual desktops. Every one of these choices, and how it stays, is each dock's own: one can always show while another hides itself or is only on one desktop. |
| **Widgets** | Right-click a dock → *Clock* puts the clock on it or takes it off (also a tick in its settings); → *Add a widget*: the **clock** (seconds, the date, other time zones; click it for the month and the other places' times), **volume** (the wheel over it turns it up or down, the middle button mutes it; click it for the volume mixer: the device sound goes to, another one for calls if you like (the telephone beside it), and every app's level, mute and how loud it is now. The button beside an app sends it to a device of its own, and Windows remembers it; *Show every device* gives each device its level and its apps. Opening the mixer, muting and going to the next device are also commands, for shortcuts, dock buttons and the magic wheel; a short sound lets you hear the new level, unless turned off in its right-click menu), **network** (the connection, the speeds if you like; click it for each adapter's use and the Wi-Fi networks in reach: search again, connect to a saved one or disconnect; a new one opens Windows' own list, where its password is typed; the first time, Windows asks whether HDE may know your location, as networks' names tell it), **battery**, **processor** (click it for the last minute; right-click → *Show each core when clicked* for a graph per core, as Task Manager's logical processors, instead of the total), **memory** and **disk** (how full a drive is, or several in one widget, removable ones and discs too: right-click → *Drives shown*; *Show new drives automatically* adds each one as you plug it in, and takes it off when it goes. Click it for every drive and how busy they are. Network drives aren't read), **now playing** (what an app plays, with its picture; back, pause and skip, on the dock too unless you turn *Show the buttons* off in its right-click menu; the middle button pauses; click it to move to another point of the piece, and for shuffle and repeat where the app has them), a **note** (click it to write), a **timer and stopwatch** (it rings and lights up when the time's up, and keeps running while HDE is closed), **files** (a folder's newest files, or the ones opened lately), the **weather**, the **calendar** and **virtual desktops** (a box per desktop, the one in use filled; rest the pointer on it for every desktop in small, live, with its wallpaper and windows, and click one to go there (right-click turns this off); the wheel over it goes to the next or the previous; click it to switch by name, rename a desktop (the pencil beside it; Enter keeps it), make a new desktop, close the one in use, or open Task View), and the **phone** (through Windows' Phone Link: a badge with what's unread; click it for the phone's battery and connection, its messages, calls and apps' notifications and recent things, each on a tab, and buttons to Phone Link's messages, calls, photos, phone screen and sending files. Click a message to open its conversation. Right-click it to show only how many there are, not what they say. Messages already read aren't shown: those opened from here, and those Phone Link's number of unread tells were read; it doesn't say which, so for the rest there's *Mark as read*. It reads what Phone Link gives Windows to show, on this PC; nothing is sent, and only which notifications were read is kept (their numbers, not what they say); a notification cleared from Windows goes from here too). Double-click a widget for the program it's about: Windows' Clock (clock, timer), the calendar, the sound, network or battery settings, Task Manager (processor, memory), This PC in Directory Opus if it's running or else in Explorer (disks), the app that's playing, Sticky Notes, the folder (files), Weather, Task View (desktops) or Phone Link. Right-click a widget for its options. They update once a second only while they're shown, not at all while a game or video runs full screen, and once a minute in battery saver. |
| **Weather and calendar** | Both are opt-in: they send or read nothing until you set them up. The **weather** asks for a place by name (click it, or right-click → *Choose a place…*); it comes from [Open-Meteo](https://open-meteo.com/), which needs no account, and only the name you search for and then the place's position (rounded to about a kilometre) are sent, every half hour at most. The **calendar** shows the date, and the month when clicked; right-click → *Show the time* makes it a clock too, with seconds and other time zones if you like. Give it a calendar's iCal (.ics) address or file (right-click → *Show a calendar's events…*: Google Calendar's secret address, Outlook's published ICS link, iCloud's public calendar) and it lists the next two weeks, repeating events included. The **clock** stays as simple as Windows' until you do the same from its menu: then it lists them under the month. The address is read every half hour and sent nowhere. Windows' own calendar needs a packaged app, so it comes with v1.0. |
| **Widgets on the desktop** | Settings → *Magic docks* → *Widgets on the desktop* → *Add a widget*: a widget on its own, below windows. Drag it to move it (it keeps its place when the resolution changes); right-click it for its options, its size, more widgets next to it and where it shows (some desktop pages, some virtual desktops). Layout snapshots (Settings → *Gardens*) keep the desktop widgets too, and restoring one puts them back. Widgets also go in gardens (*New widget garden*). |

Docks are kept in `%APPDATA%\HUMA\Docks\docks.json`.

## Magic start

HDE's own Start menu: the installed apps and nothing else (no pinned or recently used apps, no
recommendations), a search, and the account and power buttons (Settings → *Magic start*).

| Feature | How to use it |
|---|---|
| **Opening it** | The **Windows key** on its own (Win+key shortcuts still reach Windows; Settings → *Magic start* gives the key back to Windows' Start), a dock's **start button** (on any screen edge), or a **shortcut** of your own (Settings → *Magic start* → *Shortcut*). Esc, a click elsewhere or the same key or button closes it. |
| **Where it opens** | Centered on the dock's start button (at first), to its left or to its right, also with the Windows key; with no start button, at the bottom of the screen: in the middle, at the left or at the right (Settings → *Magic start*, or in the welcome). The apps and their icons are read in the background just after HDE starts, so the first opening is as quick as the rest. |
| **Win+X** | HDE's own Win+X menu: Windows' entries (installed apps, power options, Event Viewer, System, Device Manager, network connections, disk and computer management, Terminal and Terminal as administrator, Task Manager, Settings, File Explorer, Search, Run, shut down or sign out, Desktop) with the same letters, drawn as HDE's menus are. Win+X opens it, and so does a right-click on a dock's start button (Shift+right-click: the button's own menu). Settings → *Magic start* gives Win+X back to Windows. |
| **The apps** | Every classic program and Store app, from Windows' Apps folder (read through the shell's libraries, so Explorer doesn't need to run), with their own icons. The Start menu's folders open in place (Esc goes back). Apps installed since Start last looked are marked *New* until you open them. Right-click an app: *Open*, *Run as administrator*, *Open file location*, *Uninstall*. |
| **Order** | *View* (top right) → *Alphabetical*: an *All* heading, then `#` and a heading per letter. Click a letter for a screen with all of them, and click one there to jump to its apps (those with none are dimmed; *Back* or Esc returns to where you were). Or *My own order*: drag apps and folders where you want them; newly installed apps are added at the end. |
| **List or grid** | *View* → *List* (an app per row, its icon and name) or *Grid* (icons in rows that fill the width, the name under each, two lines at most). |
| **Search** | Just type: apps first (every program: also those installed without a Start menu shortcut, from Windows' list of installed programs, its App Paths and your desktop's shortcuts; found by name or by program file, such as *winword*; by initials, *vsc*; with letters left out, *vscode*, or one wrong, *chorme*; the ones you open most often first; Windows' own tools also by their English names, such as *event viewer*, when Windows is in another language), then Windows' settings (also by their English names: *feature* finds *Activar o desactivar las características de Windows*, with the English name under it), your files (from Windows Search's index, in your own folders) and *In HDE*: everything HDE can do or show (see [Finding anything in HDE](#finding-anything-in-huma)), and, with PowerToys' Command Palette, its extensions' commands under *Command Palette* (PowerToys' own, Virtual Desktops', any installed): their commands and those on the lists they open, and what their fallback commands offer for what you typed; a command runs at once, a page opens in the palette. Extensions turned off in the palette's settings are left out; Settings → *Magic start* turns this off. Enter opens the first result. |
| **Answers** | As you type, above the results: a **sum**'s result (`12*(3+4)`, `2^10`, `sqrt(2)`, `80*15%`), a **unit conversion** (`5 km to mi`, `70 f in c`, `2 gb to mib`; in Spanish too, `3 kilómetros a millas`) or a **currency conversion** (`100 usd to eur`, `$20 in £`). Last of all, a **web search** for what you typed (or, for a web address such as *example.com*, opening it). Clicking an answer (or Enter, when it's the first result) copies it. See [Answers in search](#answers-in-search). |
| **Account and power** | Bottom left, your picture and name: account settings, lock, sign out, switch user. Bottom right: the file manager, Windows settings, HDE's settings, and power: sleep, hibernate (when it's on), shut down, restart. Nothing is forced: a program with unsaved work gets Windows' own screen first. |
| **As a cascading menu** | Settings → *Magic start* → *Opens as*: the full Start, or a cascading menu as BeOS's Deskbar opens from its leaf (*Search…* for the full Start, *Applications* with the Start menu's folders as submenus, the settings, your account and power). *As the theme has it* (the default) is the cascading menu with the BeOS and Haiku and the Classic decors. |
| **Look and memory** | It follows HDE's theme (Settings → *Appearance*) and has a size of its own (Settings → *Magic start*). It's made when it opens and let go when it closes, so it takes next to no memory while closed; *Keep Start ready while closed* opens it a little faster instead. |

Its settings are kept in `%APPDATA%\HUMA\Start\start.json`.

## Magic wheel

A ring of actions around the mouse pointer (Settings → *Magic wheel*). At first it opens by
holding the middle button, or by pressing and holding with a pen or a finger.

| Feature | How to use it |
|---|---|
| **Opening it** | **Hold a mouse button** (middle at first, a side button, or right; a pen's barrel button usually counts as right): a quick click still works as always, only holding opens the menu. Or a **click with keys held** (Ctrl + middle click, say: any of Ctrl, Alt, Shift, Win and any button; the same click without the keys works as always), or a **mouse gesture** with no button held (a quick circle, or a quick shake; strict, so ordinary pointing never opens it), or a **shortcut** of your own, or the *Open the magic wheel* command on a dock button. With a **pen or touch** (a setting, on at first): a press and hold, or a tap with the pen's button, opens it there instead of the program's right-click menu, and a tap chooses. With a **game controller** (Xbox-style, a button of your choice: View, a stick pressed in, or Y): it opens over the window in front, either stick points, A chooses or enters a submenu's ring, B goes back. Near a screen edge the menu moves in, pointer and all. |
| **Choosing** | Keep holding, move towards a slice and let go; a quick **flick** works before the menu has even drawn. Or let go in the middle and click. Esc, a right click or a click elsewhere closes it. The menu never takes the focus, so the keys a slice presses land in the window it opened over. |
| **Rings** | A slice with a triangle opens its own ring outside it. When the rings run out (*Rings open at once*, 1 to 4), a submenu takes the first ring's place and the middle goes back. The middle runs an action of your choice, or closes the menu. |
| **Menus per program** | One menu for every program, and menus of their own for particular programs (by file name, such as `notepad.exe`): the one shown is for the program whose window is in front. |
| **Editing** | Settings → *Magic wheel*: drag files, folders and programs onto the tree to add them, drag slices to move them (onto a submenu: into it), or use *Add action…* (open, run, keys, any module's command), *Add submenu…*, *Add ▾* for the built-in slices, *Edit…*, *Remove*, *Up*, *Down*. The first slice is at the top, the rest go clockwise. *Import menus…* / *Export menus…* share them as `.humawheel` files. |
| **Built-in slices** | *Recent* and *Frequent* (actions run from the menu), *Clipboard* (the last 10 texts copied: choosing one pastes it; kept in memory only, never on disk, and what password managers mark as private is skipped), *Window* (minimize, maximize, close, always on top, next screen, snap left or right, next or previous virtual desktop; also commands any action can run), *Move to desktop* (each other virtual desktop, or a new one: the window the menu opened over goes there, and you with it). |
| **Looks** | Size, rings, icon size, opacity, names under the icons, **blur** behind the rings (best with the opacity lowered); colors from HDE's theme. |
| **Limits** | Over programs running as administrator Windows doesn't let HDE see the mouse or send keys, so the menu doesn't open there (that needs a signed HDE, v1.0). Windows only moves a program's own windows between virtual desktops, so HDE takes another program's window along: hidden for a moment, the desktop switched, and shown again there (never left hidden). |

Its settings are kept in `%APPDATA%\HUMA\MagicWheel\magicwheel.json`.

## Magic tabs

Windows of different programs gathered into one, with a tab for each (Settings → *HDE* → turn on
*Magic tabs*; its page is Settings → *Magic tabs*). Once on, windows are grouped only when you
group them, or by a rule you make.

| Feature | How to use it |
|---|---|
| **Grouping** | Drag a window by its title bar onto another's: a hint shows where it will go, and letting go groups them. Hold Shift (or the key you choose) to move a window without grouping. |
| **Tabs** | Above the window (over its title bar when there's no room above, as for a maximized window), or on the title bar. Click a tab to bring its window to the front; drag tabs to reorder them; pull one off the tabs to take its window out, and drop it on another window or group to move it there. The middle button or a tab's × closes its window; right-click a tab to take it out, close the others, ungroup all, rename or save the group, or never group that program. |
| **As one window** | A group moves, resizes, minimizes and restores as one. The other tabs' windows wait right behind the one in front, at the same place and size: Alt+Tab and the taskbar still list each window, bringing one forward makes its tab the one in front, and if HDE ends every window is simply there. |
| **Rules** | A program's new windows grouped by themselves: with the program's other windows, or into a group of a name you choose. Programs can be marked never to be grouped, and new windows wait a moment before joining (some programs move theirs first). |
| **Keys and commands** | Next and previous tab (Ctrl+Win+Page Down / Page Up at first) and taking the window in front out of its group, on HDE's *Shortcuts* page; also commands for docks, the magic wheel, Start and the Command Palette, with *Open a saved window group*. |
| **Saved groups** | *Save the group…* on a tab's menu remembers it by its programs; opening it starts each program and groups their windows as they appear. Groups open when HDE ends are grouped again when it starts, if their windows are still there. |
| **On the docks** | A dock showing open windows has one button for a group (the tab in front's icon and title, or the group's name), with its windows in its menu; clicking it goes round them. |
| **Limits** | Dialogs, tool windows and windows that stay on top aren't grouped. Windows of programs run as administrator are, once HDE's helper for them runs: Windows lets only a program run as administrator move those, so dragging one onto a group (or a window onto one of them) asks whether to start it, and then Windows asks too. The helper (`AdminHelper\Huma.AdminHelper.exe`, a small program of its own) lasts until HDE closes; it only moves, sizes, shows, minimizes and closes windows of programs run as administrator and takes their title bars off or puts them back, takes this only from the HDE that started it, and puts every title bar back when it ends. Programs that draw their own title bars (browsers, Office, many modern apps) can be grouped, but tabs on the title bar may cover some of what they draw there. |

Its settings are kept in `%APPDATA%\HUMA\MagicTabs\magictabs.json`.

## Magic desktops

Settings → *Magic desktops*, the Magic desktops module's page (Settings → HDE → Modules turns it
off: then none of this is loaded). Beside Explorer these are Windows' virtual desktops; with HDE as
the shell, HDE's own.

| Feature | How to use it |
|---|---|
| **Desktop names** | Name each desktop (Home, Work…). Windows' desktops are named through Explorer's internal interface, so Task view shows the names too; HDE checks that interface against what Explorer records before using it, and if this Windows has another one, the names are left to Task view. HDE's own desktops keep their names with HDE's settings. |
| **Window rules** | Pick an app (one open now), then what happens to each new window of it as it opens: its **desktop** (it goes there without taking you along), its **place and size** (*Use where it is now* takes them from one of its windows; on another screen setup it goes in proportion, or to the main screen), **shown** normal, maximized or minimized, **always on top**, and, with HDE's own desktops, **on every desktop**. Whatever a rule leaves as it is, the window does as it likes. Windows already open stay as they are; *Apply now* puts them in place too. |
| **HDE's own desktops** (as the shell) | A **wallpaper** for each desktop (*Wallpaper…*), shown while it's the one in use, the usual one elsewhere (Windows' slideshow waits meanwhile; Windows' own setting is never changed). *Each screen switches desktops on its own*: switching changes only the screen in use. **Win+Tab** shows the desktops above the windows: click one to go there, drag a window's picture onto one to send it there, or add a new one. |
| **Limits** | Windows run as administrator can't be moved to another desktop by HDE. |

## Magic sets

Settings → *Magic sets*, the Magic sets module's page (Settings → HDE → Modules turns it off: then
none of this is loaded, no actions and no watching PowerToys' file).

| Feature | How to use it |
|---|---|
| **App sets** | Arrange windows, then *Save the open windows as an app set*: each app's window, size, place, screen, desktop and whether it was maximized or minimized. Opening the set switches to its desktop, moves apps already open into place (or, if you prefer, always opens them again), starts the others and puts their windows in place as they appear. On another screen setup, windows go to the same screen in proportion, or to the main one. Remove apps from a set, rename it, or replace it with the windows open now. |
| **Opening a set** | From a dock, the magic wheel, Start or the Command Palette (*Open app set …*), or with keys of its own on HDE's *Shortcuts* page. *Save the open windows as an app set* is a command too. |
| **PowerToys Workspaces** | Workspaces made in PowerToys are offered as actions too (*PowerToys: …*), and opened by PowerToys. |
| **Reopening the last session** | *Reopen the apps open at sign-out when I sign in again* (on at first): the open apps are saved as you sign out or shut down, every desktop, and opened in their places as soon as HDE next starts; only an app that Windows starts by itself at sign-in is given a few seconds to open first, so nothing opens twice. Saved only at sign-out and forgotten once reopened, so starting HDE again during a session opens nothing; apps already open by then are moved into place. |
| **Limits** | An app set starts each app as it's started from Start (no saved files or tabs); apps that open their window much later than 30 seconds are left where they open. |

Both keep their settings in `%APPDATA%\HUMA\desktops.json`.

## Spells

Settings → *Spells*, the Spells module's page (Settings → HDE → Modules turns it off: then
none of this is loaded, no hook and no touchpad reading).

| Feature | How to use it |
|---|---|
| **Touchpad gestures** | Swipes up, down, left and right and taps with **three or four fingers** on a precision touchpad, each set to an action. As Windows has them at first: up for the overview, down to show the desktop, three fingers sideways for the window used before, four for the desktop beside, a three-finger tap for search, four for the notifications. Beside Explorer, Windows does them itself, so HDE answers them only as the shell at first (*Always* is there too: set Windows' own to *Nothing* then). The touchpad's contacts are read as Windows reports them to programs; nothing is kept from Windows. |
| **Mouse spells** | Off at first. Hold the keys (**Ctrl+Alt** at first, or the right or middle button) and draw a sign with the mouse: straight strokes up, down, left or right, up to six ("↓→": down, then right). Letting go runs what the sign does; a click or another key on the way calls it off, so Ctrl+Alt+click and the like work as always. The sign and what it will do are drawn on the screen while you make it. A few signs come ready (↑ maximize, ↓ minimize, ← back, → forward, ↑↓ the overview, ↓↑ the desktop, →← the window before, ↓→ and ↓← the desktops beside); *Add a sign…* records a new one: draw it in the box, then choose its action. |
| **The trail** | While a spell is cast, its path is drawn on the screen with what it will do; choose how it looks: a **line**, or with no line at all: a **glow**, a **comet**, a **rainbow**, **sparks**, **bubbles** or **stars** (Settings → *Spells*, with a box to try each one by drawing in it). |
| **Screen corners and edges** | Off at first. Give any of the four corners or the four edges an action: push the pointer into a corner (it runs after a moment, 150 ms at first, or at once) or hold it at an edge (600 ms at first). Only corners and edges with no other screen beyond them count; the ends of an edge belong to its corners. It runs once each time the pointer gets there, not while a mouse button is held (dragging is left alone), and not over a full-screen program unless you tick *Also over full-screen programs*. |
| **Actions** | Any action: open an item, run a program, press keys, or any module's command. The module adds its own: the overview, show the desktop, next and previous desktop, the window used before, minimize, and maximize or restore. Beside Explorer they use Windows' own; as the shell, HDE's. |

They're kept in `%APPDATA%\HUMA\Spells\spells.json`.

## Magic snap

Settings → *Magic snap*, the Magic snap module's page (Settings → HDE → Modules turns it off).

| Feature | How to use it |
|---|---|
| **Keys** | **Ctrl+Win+Alt** and: the arrows for the halves (left and right again go on to two thirds, then a third), **U I J K** for the quarters, **D F G** for the thirds, **E T** for two thirds on the left or right, **X** to center the window at its size, **M** to maximize or restore, **Backspace** to put it back where it was before HDE placed it, and **Z** for the layout picker. Every key can be changed or cleared in HDE's settings → *Shortcuts*. They act on the window in front, on its own screen's work area. |
| **Dragging to an edge** | Drag a window's title bar to the left or right edge for a half (near the ends: a quarter), or to the top to maximize it (near the ends: a quarter); an outline shows where it will go. Dragging a window HDE placed away from its place gives it back its earlier size. *Automatic* at first: on only when Windows' own snapping isn't (as the shell, or with *Snap windows* off) and FancyZones isn't running, or *Always*, or *Off*. |
| **Layout picker** | Rest the pointer on a window's maximize button for a moment for eight layouts (halves, thirds, quarters, two thirds and a third, …); click a part to put the window there. Also by a key (Ctrl+Win+Alt+Z): Esc closes it. *Automatic* at first: on only when Windows doesn't show its own snap layouts there. |

They're kept in `%APPDATA%\HUMA\MagicSnap\magicsnap.json`.

## Answers in search

Start's search and the desktop's search (Gardens') answer some things as you type, above the
results, whatever modules are on; Settings → *HDE* → *Answers in search* turns each off and picks
the web search engine.

| Answer | What it does |
|---|---|
| **Sums** | `+ − × ÷` (also `* x /`), `^` powers, `%` percent (`80*15%` is 12), brackets, `√`, `sqrt sin cos tan asin acos atan` (radians), `ln log exp abs round floor ceil`, `π` and `e`; `2π` and `3(4+1)` multiply. The decimal point is `.`, and your language's own (`,`) too. A number alone or a date is no sum. |
| **Unit conversions** | A number, a unit, *to* (*in*, *as*, *en*, *a*) and another unit of the same kind: length, mass, volume, temperature, area, speed, time and data (kB, MB… by thousands, KiB, MiB… by 1024s). By symbol or name, English or Spanish, singular or plural. |
| **Currency conversions** | About 30 currencies, by code (*usd*, *jpy*), symbol (*€ $ £ ¥*) or name (*euros*, *dólares*), at the European Central Bank's reference rates. The rates are fetched only when a conversion is typed, at most twice a day, from the bank's fixed address (nothing you type is sent), and kept in `%APPDATA%\HUMA\currency-rates.xml`. |
| **The web** | The last result: search the web for what you typed, with Bing, Google, DuckDuckGo, Ecosia, Startpage or an address of your own (`{0}` where the words go). A web address typed (*example.com*, *www.…*, *https://…*) is opened instead. |

Clicking a sum or a conversion copies its result; nothing is copied or opened until you choose it.

## Finding anything in HDE

Everything HDE can do or show can be found by typing, in Start's search or in PowerToys' Command
Palette: every module's actions (*Open the magic wheel*, *Move the window to the next virtual
desktop*…), each section of the settings, the other tabs of your docks, every widget (in a dock or
on the desktop: choosing it opens its flyout, switching the dock to its tab first), the magic
menus made for particular programs, the desktop's other pages, and Windows' virtual desktops (go to
one, a new one, Task View). Several words find what has them all: *bottom clock* is the clock of
the dock called Bottom.

| Feature | How to use it |
|---|---|
| **In the Command Palette** | With HDE's extension installed (Settings → *HDE* → *PowerToys Command Palette*, whatever modules are on; the same extension has the gardens' search), the palette's main list has a **HDE** page (everything, as you type; nothing typed lists it all) next to *Search your gardens*, and the best match from each shows in the main list as you type. Choosing a result runs it in HDE, which comes to the front for what it opens. |
| **As an action** | *Find in HDE…* (a command for dock buttons, magic wheel slices, Start or a shortcut) opens HDE's page in the palette, with a text of your own typed if the action has one (*Text* in the action editor). Without the palette or the extension, it opens Start's search with that text instead. *Search in HDE's Start* does that always. |
| **Without PowerToys** | Start's search finds the same things, under *In HDE*. |

The palette asks HDE over a named pipe only your user can open (`Huma.Search.<SID>`); nothing is
kept anywhere. Garden items come from Gardens over its own pipe, so they're there only while the
Gardens module is on; HDE's page works whichever modules are on.

## Install

Download `HUMA-<version>-x64.msi` from the [releases](https://github.com/huma2000/huma-desktop-environment/releases) and run it. It installs for all users to
`C:\Program Files\HUMA` (Windows asks for permission once), adds HDE to the Start menu
and offers to start it right away. The folder can't be changed: in Program Files only administrators
can write, so no other program can alter HDE's files. It needs 64-bit Windows 10 or 11; .NET is included, nothing
else to install.

- **Not signed:** HDE isn't code-signed, so Windows shows
  *Windows protected your PC* for a downloaded installer (*More info* → *Run anyway*) and an
  *Unknown publisher* when it asks for permission. Windows 11's **Smart App Control**, where it's
  on, blocks unsigned programs altogether and lets no one make an exception: HDE can't run there
  until it's signed by a certificate Windows trusts (only fresh installs of Windows can have it
  on; Settings → Privacy & security → Windows Security → App & browser control shows it).
- **The Command Palette extension** (HDE's settings → *HDE* → *PowerToys Command Palette*): an
  app package, which Windows only installs signed. While HDE isn't, installing it signs it on
  your PC: a certificate is made for that one package, the package is signed, the certificate is
  trusted on this PC for installing apps (Trusted People, not as a root) and its key is thrown
  away, so nothing else can ever be signed with it. Trusting it is why Windows asks for
  permission. Uninstalling HDE removes those certificates.
- **Upgrade:** run the installer of a newer version. It closes HDE (bringing any hidden icons
  back first) and replaces it in place; your gardens and settings stay. The exception is
  an upgrade from 0.36.1 or older: the gardens' settings start afresh (docks and the other modules
  keep theirs), buttons that run a gardens' command are
  chosen again, and the Command Palette extension is installed again from Settings (Windows'
  Settings → Apps removes the old one).
- **Uninstall:** Settings → Apps → HUMA Desktop Environment → Uninstall. HDE is closed the normal way first,
  so icons hidden in rolled-up gardens, tabs or other pages come back to your desktop, and its
  then **nothing of HDE is left**: its settings, backups and log (`%APPDATA%\HUMA`), its registry key, its "Start with Windows" entry,
  its entries in Windows' right-click menus and its Command Palette extension all go. To keep your
  settings, first use HDE's settings → *HDE* → *Save settings to a file…* (a `.humasettings`
  file); *Load settings from a file…* brings them back after reinstalling, or on another PC.
- **Updates:** HDE looks for a new release on GitHub once a day (HDE's settings → *HDE* →
  *Updates* turns it off, or looks now; only GitHub is asked and nothing about you is sent). A
  new version is announced once from HDE's tray icon; the settings show what's new and install it
  when you ask: the installer is downloaded, checked against GitHub's SHA-256 (without one it
  isn't installed) and, once HDE is signed, for the same signer as the HDE you have, and
  started; it then works as an upgrade by hand does.
- **Settings files from others:** loading a settings file or a magic wheel shows every program,
  file and address it could start or connect to, before anything changes. The apps that were open at someone's
  last sign-out don't come along. A settings file also holds private addresses, such as your
  calendars', so don't share yours.
- **Not as administrator:** started as administrator, HDE starts itself again with your ordinary
  rights, or says why it can't. Where Windows has no ordinary rights to go back to (UAC off, the
  built-in Administrator), it runs as it is.
- **Touch screens:** whatever scrolls in HDE's windows follows the finger and glides on, as elsewhere in
  Windows; a finger across it still works a slider or drags, and a tap is a click.
- **HDE as the shell (experimental):** HDE's settings → *HDE* → *HDE as this account's shell*
  makes Windows start HDE instead of Explorer at your next sign-in (this account only; it asks
  first). HDE then starts your startup programs, shows programs' balloons, keeps the docks'
  space clear and takes Win+D, Win+E, Win+R and Win+I; opening a folder still opens Explorer's
  window. Without Explorer HDE gives back Alt+Tab, virtual desktops, the notification center, quick
  settings and the volume and media keys with its own (see [docs/explorer-inventory.md](docs/explorer-inventory.md#hde-as-the-shell-v032)).
  If HDE crashes as the shell it's started again, and after three crashes in two minutes Explorer
  gets its place back by itself; closing HDE brings Explorer for that session. Try it in a test
  account first. To get Explorer back: switch it off and sign out, or press Ctrl+Alt+Delete → Task
  Manager → *Run new task* → `"C:\Program Files\HUMA\Huma.exe" --explorer`. Uninstalling HDE switches it off.
- **Backups:** every setting is backed up by itself once a day (when something changed) to
  `%APPDATA%\HUMA\Backups`, keeping the newest 10. HDE's settings → *HDE* → *Backups* lists
  them, loads one back (HDE restarts; how things are now is backed up first), or makes one now.

Command-line options used by the installer, also handy on their own: `Huma.exe --exit` closes
the running HDE the normal way, and `Huma.exe --uninstall` also removes everything HDE keeps
for this user (as above). `Huma.exe --setup` opens Gardens' setup wizard (starting HDE if
it isn't running), and starting HDE while it runs opens its settings.

## Privacy policy

HDE collects nothing about you and sends nothing about you anywhere: no telemetry, no crash
reports, no usage counts. It goes on the network only for these, and only to the places named:

- **Updates:** once a day it asks GitHub (`api.github.com`) for this project's newest release,
  and downloads the installer from GitHub when you ask it to install one. HDE's settings → *HDE* →
  *Updates* turns this off.
- **Currency conversions** in search (when you type one): the European Central Bank's daily
  rates (`ecb.europa.eu`), kept for 12 hours.
- **The weather widget** (when you add one): Open-Meteo (`open-meteo.com`), for the place you
  give it.
- **A calendar widget's feed** (when you add one): the address you give it.
- **Web searches** you start from search, and links, open in your browser, with the search engine
  you choose.
- **PowerToys**, if you ask HDE to install it: Windows' own installer, winget, downloads it.

This is enforced, not only promised. One class,
[NetworkAccess.cs](src/Core/Huma.Core/NetworkAccess.cs), makes every connection, over https (except
to a calendar whose address you gave as http), to the computers named for each use and no others,
redirects included; it only asks, and sends no cookies or sign-ins. Before anything else runs, HDE
shuts every other way .NET and WPF have of fetching an address, so a theme, a picture or a
notification made by somebody else can't make it connect anywhere, and the tests fail if any other
source gets a way to the network. WPF, the framework its windows are made with, counts which
controls programs use and gives that to Windows' diagnostics: HDE turns that off.

What isn't HDE: Windows itself (its diagnostics, its crash reports, checking a signature), the
Command Palette extensions you have installed (Start's search asks them for results, and they are
other programs), other programs' previews in *Magic look*, and files you keep on a network drive or
in the cloud.

## Build and run

Requirements: Windows 10/11 and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet build
dotnet run --project src/Huma
dotnet test          # unit tests: rule engine, config model, config files, shortcut text
```

The .NET SDK itself reports the commands run with it to Microsoft; set `DOTNET_CLI_TELEMETRY_OPTOUT=1`
to turn that off (the installer's build does). None of it is in HDE.

`dotnet build` also builds the Command Palette extension (`src/Huma.CommandPalette`) into
`CommandPalette\` next to Huma.exe, where Settings installs it from. A plain build only has its
loose files, which install with Windows' developer mode (Settings → System → For developers);
the installer also carries it as a package (`Huma.CommandPalette.unsigned.msix`, made with
the Windows SDK's makeappx), which installs without it: see below.

To build the installer (publishes a self-contained build and the extension compiled to native
code, then makes the MSI with the WiX Toolset, restored from NuGet; the native compile needs Visual
Studio's *Desktop development with C++* tools):

```powershell
powershell -File installer/build.ps1      # -> artifacts\HUMA-<version>-x64.msi
```

The app icon is drawn by `tools\make_icon.ps1` from HDE's mark, `src\Core\Huma.Core\Themes\Logo.xaml` (it writes `src\Huma\Assets\huma.ico`).

HDE's settings (`huma.json`), the theme (`theme.json`) and the error log (`huma.log`) live in `%APPDATA%\HUMA\`, and each
module's settings in a folder of its own there: Gardens' settings, snapshots and backups in
`%APPDATA%\HUMA\Gardens\`.
`Huma.exe --diag` writes a read-only report of what Gardens sees on the desktop to
`%APPDATA%\HUMA\Gardens\diag.txt`, plus `diag-blur.png`, a preview of a blurred garden background. `Huma.exe --diag-park` checks that this Windows version keeps
icons parked (it parks one icon for a moment and puts it back exactly where it was).

## Translations

Each module keeps its own interface text; the Gardens module's is in
`src/Modules/Gardens/Resources/Strings.resx` (English) and
`Strings.es.resx` (Spanish). Each is generated from a table in `tools/make_resx.py`, so
every language always has the same keys:

```powershell
python tools/make_resx.py src/Modules/Gardens/Resources
python tools/make_resx.py src/Modules/MagicDocks/Resources docks
python tools/make_resx.py src/Modules/MagicStart/Resources start
python tools/make_resx.py src/Modules/MagicWheel/Resources magicwheel
python tools/make_resx.py src/Modules/Groups/Resources groups
python tools/make_resx.py src/Huma/Resources host
```

To add a language: add a column to the table (and a `write(...)` line), then add the language
to `Loc.Languages` in `src/Core/Huma.Core/Loc.cs` and to `SatelliteResourceLanguages` in
`Gardens.csproj`.

## Project layout

```
src/Huma/                  the program (Huma.exe): starts the modules that are on, one copy per
                           session, closes them the normal way
  Program.cs                 entry point; helper modes (watchdog, --exit, --uninstall, --shell-services) without WPF
  App.xaml(.cs)              the running HDE: theme resources, single instance, modules' lifetime
  ModuleCatalog.cs           the modules, and loading the ones that are on
  HostSettings.cs            huma.json: which modules are on, the language, the splash screen
  Splash.cs                  the splash screen while the modules start, on a thread of its own
  ModuleLabel.cs             a module in a list: its icon, name and what it does
  PowerToysOffer.cs          the welcome's offer to install PowerToys
  WelcomeWindow.cs           the welcome at the very first start: HDE's parts, then each module's questions (IHumaModule.Welcome)
  SettingsWindow.cs          the one settings window: each module's pages, then Shortcuts, Appearance and HDE's (modules on/off, backups)
  ShortcutsPage.cs           every module's shortcuts that work everywhere, in one list
  AppearancePage.cs          the theme: presets, mode, accent, type, corners, every color, .humatheme files
  InstanceSignals.cs         closing for the installer, showing the settings on a second start
  SettingsTransfer.cs        all settings to and from a .humasettings file
  SettingsBackups.cs         a backup of every setting once a day, the newest 10 kept
  HostSearch.cs              what HDE itself offers to searches (commands, settings, desktops), "Find in HDE…"
  ShellGuard.cs              as the shell: starts HDE again if it crashes, gives Explorer its place back if it keeps crashing
  ShellMode.cs               HDE as this account's shell (--shell): sets it up; started so, the Shell module is loaded
  Resources/Strings*.resx    the program's own text (python tools/make_resx.py src/Huma/Resources host)
src/Core/Huma.Core/        HDE's core, shared by every module (it references none of them)
  HumaModule.cs              the module contract (IHumaModule) and names every process shares
  HumaSettings.cs            settings pages, and opening the settings window from any module
  HumaShortcuts.cs           every module's shortcuts that work everywhere, and clashes between them
  HumaTray.cs                HDE's notification-area icon; modules add their part of its menu
  HumaIcons.cs               HDE's own icons, drawn: the mark, each module's and each settings page's
  Themes/Logo.xaml           HDE's mark (the program's icon is made from it)
  Themes/Controls.xaml       control styles in the theme's colors, for every module's windows
  Loc.cs                     language selection + string lookup in every module's strings
  Log.cs                     the error log
  DisplaySetup.cs            monitors: bounds, usable area, scaling, the setup's key
  ExplorerDesktops.cs        Windows' desktops through Explorer's internal interface (checked first): names, moving windows
  Desktops/DesktopPlans.cs   what HDE keeps for the desktops: names, rules, app sets (desktops.json)
  Desktops/OpenWindows.cs    the open windows: app, frame, state, screen (Magic desktops' and Magic sets')
  VirtualDesktops.cs         Windows' virtual desktops from the registry, and watching them
  DesktopLayer.cs            docks always above gardens, whatever moves them
  DesktopPages.cs            the desktop pages (published by Gardens, followed by docks)
  ThemeSpec.cs               the theme as data (theme.json, .humatheme): colors per light/dark, type, corners; presets
  PeriodThemes.cs            the presets after earlier Windows and Macs
  OwnFrame.cs                HDE's windows' own frames: PeriodFrame.cs (Windows and Mac), HaikuFrame.cs
  NetworkAccess.cs           the only way to the network: which computers each use may ask; everything else shut
  TouchScroll.cs             scrolling with a finger, for everything that scrolls in HDE's windows
  LocalFile.cs               files named by others: only those on this PC
  Theme.cs                   the theme in use: Huma.* resources for every window, colors, fonts, corners, text contrast
  HumaAction.cs              actions (open, run, press keys, module commands), running them, the button that ran one
  HumaSearch.cs              what every module offers to searches, and their order (Start, the Command Palette)
  Answers/                   answers in searches: Calculator.cs, Conversions.cs (units), Currencies.cs (ECB rates),
                             SearchAnswers.cs (which are on, the web search and addresses)
  HumaSearchServer.cs        answers HDE's page in the Command Palette (named pipe; HumaSearchProtocol.cs, shared)
  CommandPalette.cs          finding the Command Palette and the extension, opening the palette on a page
  ExtensionSigning.cs        signing the extension's package on this PC (a key used once, then thrown away)
  ActionEditor.cs            the action editor shared by the modules
  GlobalHotkey.cs            a keyboard shortcut that works from anywhere (Start's, the magic wheel's)
  InputDialog.cs             asking for a line of text
  ConfirmDialog.cs           a yes/no question that comes to the front
  Eyedropper.cs              picks a color from anywhere on screen
  WindowTracker.cs           the open windows, filtered like the taskbar, and which ask for attention
  Shell/WindowApps.cs        a window's app (AppUserModelID), name and icon; activating, minimizing, closing
  Shell/WindowThumbnail.cs   live window pictures drawn by Windows (DWM thumbnails)
  Shell/PhoneLink.cs         the phone, as Windows' Phone Link tells of it (notifications, badge, Start card)
  Shell/PhoneRead.cs         which of the phone's messages were read
  Shell/ToastStore.cs        Windows' list of notifications, read-only
  Shell/WiFi.cs              Wi-Fi networks: listing, searching again, connecting to saved ones (WLAN API)
  Shell/InstalledApps.cs     the installed apps (Windows' Apps folder), their Start menu folders and icons; shell folders
  Shell/WorkAreas.cs         without Explorer: bands kept clear for docks and other programs' app bars
  Shell/TrayService.AppBars.cs without Explorer: other programs' app bars, answered as Explorer would
  Shell/ShellPanels.cs       the commands that open other modules' panels (quick settings, notifications)
  FancyZones.cs              whether PowerToys FancyZones would take Win+arrows (settings' hint)
  Native/WindowFrames.cs     windows' visible frames, and putting a frame exactly somewhere
  OwnDesktops.cs             HDE's own desktops for the core and modules (the Shell module provides them)
  Shell/TaskSwitcher.cs      without Explorer: Alt+Tab and Win+Tab with live pictures (Win+Tab: the desktops too)
  MemoryTrim.cs              giving memory back while idle
  Look/                      magic look: its window, File Explorer's preview handlers, the mark of the web
  PowerToys.cs               finding PowerToys, Peek, the Command Palette; installing the extension
  Gestures.cs                mouse gestures and the programs left out of them
  Shell/StartupPrograms.cs   the Run keys' and Startup folders' programs, started once per sign-in
  Launch.cs, DesktopPaths.cs opening items, Explorer, the desktop folders
  StartupRegistration.cs     "start with Windows"
  Native/NativeMethods.cs    Win32 calls and structures every module uses
src/Modules/Gardens/        the Gardens module (gardens): a library Huma.exe loads
  GardensModule.cs          starting and stopping it, its command-line options
  Models/AppConfig.cs        gardens + settings (serialized to config.json)
  Resources/Strings*.resx    interface text (English, Spanish)
  Services/
    GardenManager.cs         gardens, icon membership + arrangement, rules, snapshots
    GardenManager.*.cs       its parts for labels and pictures, when gardens show, new items,
                             HDE's own desktop (Drawn)
    LooseGrid.cs             HDE's own desktop: which cell each loose item goes in
    ItemLabels.cs            label colors, names, reading them from the command line
    GardenPictures.cs        garden pictures: keeping copies, cleaning up, loading, painting
    DesktopIcons.cs          reads/moves real desktop icons (IFolderView)
    BackdropHost.cs          garden backdrops on their own thread
    PlacementMath.cs         per-setup garden placement, moving gardens between screens
    DesktopWatcher.cs        reacts to new/renamed/deleted desktop files
    DesktopMouseHook.cs      desktop gestures (quick-hide, right-drag to draw), on its own thread
    DesktopKeyHook.cs        desktop keys: magic look, type to search, on its own thread
    DesktopHitTest.cs        icon/garden rectangles the mouse hook reads without the UI thread
    DesktopChangeMonitor.cs  Explorer desktop change events (replaces constant polling)
    PortalDrop.cs            copy/move files dropped onto a portal
    PortalBrowsing.cs        browsing inside a portal: folder tree, Up, per-folder views, search
    IconParking.cs           parking hidden icons off screen + bringing them back
    Watchdog.cs              brings parked/hidden icons (and Explorer's, under HDE's desktop) back if Gardens dies
    WallpaperBlur.cs         copies of the wallpaper: frosted blur, Mica, sharp, main color
    LooksController.cs       icon tint, fade and privacy: what to change, revealing on hover
    IconLooks.cs             tinting icon pixels, the wallpaper's main color
    Snapping.cs              snapping gardens to edges, each other and a grid
    GardenOptions.cs         choices shared by garden menus and the settings window
    GardenStyle.cs           a garden's look, for copy and paste style
    GardenTabs.cs            gardens merged into tabs, tabs taken out into gardens
    RuleEngine.cs            sorting rules: matching, priority, descriptions
    DesktopSetup.cs          the setup wizard's kinds of items, grouping and garden layout
    Hotkeys.cs               global keyboard shortcuts (peek, search, pages)
    SearchServer.cs          answers the Command Palette extension's searches (named pipe)
    SearchProtocol.cs        the messages between Gardens and the extension (shared with it)
    TrayIcon.cs              notification-area menu
    ConfigStore.cs           JSON persistence + snapshots
  Native/                    Win32 / shell interop, backdrop window, icon veil (paints over
                             real icons), icon rectangles read from Explorer, thumbnails,
                             preview handlers (PreviewHandlerHost.cs)
  Views/GardenWindow.xaml    the garden chrome (and the items of gardens that draw them)
  Views/SettingsPanel.xaml   its page in HDE's settings window (General, Shortcuts, Gardens, Rules)
  Views/LooseDesktop.cs      HDE's own desktop: the loose items, drawn on a layer over each screen
  Views/GardenSetup.cs       the setup's choices and pages (also in HDE's welcome)
  Views/SetupWizard.cs       the setup wizard window (from the settings and the tray)
  Views/SearchWindow.xaml    search across all gardens
  Views/PowerToysPanel.cs    the search: Gardens' own or PowerToys' (settings, wizard)
  Views/PageIndicator.cs     the "page 2 of 3" overlay when switching pages
src/Modules/MagicDocks/           the Magic docks module: a library Huma.exe loads
  MagicDocksModule.cs             starting and stopping it, its settings page
  Models/DocksConfig.cs      docks, tabs and items (serialized to docks.json)
  Services/DockManager.cs    the docks' windows and every change to them
  Services/DockLayout.cs     where a dock goes on its screen and edge, or floating
  Services/DockDrag.cs       where a dragged dock stays: an edge, how far along it, or floating
  Services/AppBar.cs         reserving an edge, as the taskbar does
  Services/EdgeBand.cs       one reserved band per screen edge, shared by the docks there
  Services/FullScreenPrograms.cs which screens a game or a video fills
  Services/TaskbarHider.cs   hiding Windows' taskbar where a dock takes over, and always giving it back
  Services/WinKeys.cs        the taskbar's shortcuts (Win+number, Win+T, Win+B) for the docks
  Services/DockLook.cs       colors and zoom
  Services/RunningApps.cs    open windows grouped by app, in a steady order; which one a click brings
  Services/DocksStore.cs     JSON persistence
  Views/DockWindow.cs        one dock: items, tabs, menus, dragging and dropping, autohide
  Views/DockWindow.Drag.cs   moving the dock itself, filling its edge, coming forward while keys are held
  Views/DockWindow.Arrange.cs its items unlocked and dragged into another order, the line where a drop goes
  Views/ItemMover.cs         an item held and the others making room, on the dock and in the settings
  Views/DockItemList.cs      a dock's items as a list to drag, in the settings
  Views/DockDropHint.cs      where a dragged dock will stay on the edge
  Views/FolderPopup.cs       folders shown as a stack or a grid
  Views/DeleteTabDialog.cs   deleting a tab: its items go with it, move, or it stays
  Views/WindowPreview.cs     previews of an app's open windows, and a window's own menu
  Views/BalloonToast.cs      programs' balloon notifications, shown when there's no Explorer to show them
  Views/MenuFocus.cs         menus of windows that never take the focus, usable from the keyboard
  Views/DocksPanel.cs        its page in HDE's settings window: tabs for docks, desktop widgets, notification area
  Views/DocksPanel.Docks.cs  the docks tab: all docks, a card per dock, its settings in tabs, what's on it
  Views/DockScreenMap.cs     the screens drawn small, with the docks where they are
  Views/FirstDockPage.cs     the first dock's page in the welcome
  Views/DockPlaces.cs        where a new dock goes: "Add a dock"'s choices
src/Modules/MagicStart/           the Magic start module: HDE's Start menu, a library Huma.exe loads
  MagicStartModule.cs             starting and stopping it, its settings page
  Models/StartSettings.cs    order, view, keys, size, the user's order and new apps (start.json)
  Services/StartMenu.cs      opening and closing it: the command, the Windows key, the shortcut
  Services/StartList.cs      headings, the user's order, new apps, search ranking (no interface)
  Services/LoneWinKey.cs     the Windows key pressed on its own, without Windows' Start opening; Win+X
  Services/QuickLinks.cs     the Win+X menu's entries (Views/QuickLinkMenu.cs draws it)
  Services/FileSearch.cs     files from Windows Search's index
  Services/Power.cs          lock, sign out, switch user, sleep, hibernate, restart, shut down
  Services/Account.cs        the user's name and account picture
  Views/StartWindow.cs       the menu itself: list or grid, folders, search, account and power
  Views/StartPanel.cs        its page in HDE's settings window
src/Modules/MagicWheel/      the Magic wheel module: a ring of actions, a library Huma.exe loads
  MagicWheelModule.cs          starting and stopping it, its settings page
  Models/WheelSettings.cs    button, shortcut, looks, menus per program, slices, usage (magicwheel.json)
  Services/WheelController.cs opening, which slice is under the pointer, rings, running the choice
  Services/WheelMouseHook.cs   the held button, everywhere: a quick click given back, clicks while open
  Services/GestureRecognizer.cs a circle or a shake from the pointer's path (no interface)
  Services/Gamepad.cs        game controllers (XInput, polled): the opening button, the sticks, A and B
  Services/WheelGeometry.cs  where the slices are: angles and rings (no interface)
  Services/Slices.cs         a menu's slices, and what the built-in ones hold now
  Services/ClipboardRing.cs  the last texts copied, in memory only
  Services/WindowActions.cs  the window slice's commands: minimize, zoom, close, on top, screen, snap
  Services/WheelStore.cs     magicwheel.json and .humawheel files
  Views/WheelWindow.cs       the rings, drawn without ever taking the focus
  Views/WheelPanel.cs        its page in HDE's settings window: the menus as a tree
src/Modules/MagicTabs/       the Magic tabs module: window groups, a library Huma.exe loads (off at first)
  MagicTabsModule.cs         starting and stopping it, its commands and shortcuts, its settings page
  Models/TabsSettings.cs     dragging, tabs, rules, never grouped, keys, saved and open groups (magictabs.json)
  Services/GroupManager.cs   the groups: following windows, the tabs behind the one in front, dragging, rules
  Services/GroupLogic.cs     the decisions that need no windows: tabs' order and widths, rules, restoring
  Services/Win.cs            which windows can be grouped, their frames, moving them
  Views/TabStrip.cs          a group's tabs, on the window in front, never taking the focus
  Views/DropHint.cs          where a dragged window would go
  Views/TabsPanel.cs         its page in HDE's settings window
src/Modules/MagicDesktops/   the Magic desktops module: desktop names, apps on desktops
  MagicDesktopsModule.cs     starting and stopping it, its settings page
  Services/WindowRules.cs    window rules: desktop, place and size, state, on top (a window hook only while there are rules)
  Views/MagicDesktopsPage.cs its page in HDE's settings window
src/Modules/MagicSets/       the Magic sets module: apps opened together, the last session reopened
  MagicSetsModule.cs         starting and stopping it, its settings page
  Services/AppSets.cs        sets of apps opened together in their places; PowerToys Workspaces as actions
  Services/LastSession.cs    the apps open at sign-out, reopened at the next sign-in (if wanted)
  Views/MagicSetsPage.cs     its page in HDE's settings window
src/Modules/QuickSettings/   the QuickSettings module: one panel for volume, output, brightness, Wi-Fi, battery
  QuickSettingsModule.cs     starting and stopping it: its command (Win+A as the shell)
  Views/QuickSettingsPanel.cs the panel
  Services/Brightness.cs     screens' brightness (WMI)
  Services/NightLight.cs     Night light on and off (the state Windows' Settings keeps)
src/Modules/Spells/          the Spells module: mouse signs, touchpad gestures, screen corners
  SpellsModule.cs            starting and stopping it, its settings page
  Models/SpellSettings.cs    when the touchpad is answered, its gestures, the mouse's trigger and signs, the trail's style (spells.json)
  Services/SpellController.cs starting what's on, running what a spell does
  Services/TouchpadReader.cs the precision touchpad's contacts (raw input, HID reports read with HidP)
  Services/TouchpadRecognizer.cs three- and four-finger swipes and taps from the contacts (no interface)
  Services/MouseSpellHook.cs   the held keys or button and the pointer's path (low-level hooks, own thread)
  Services/StrokeRecognizer.cs a sign's strokes from the pointer's path (no interface)
  Services/SpellCommands.cs   the overview, show desktop, desktops, the window before, minimize, maximize
  Views/SpellTrail.cs        the spell drawn on the screen while it's cast
  Views/TrailPainter.cs      the trail's styles: line, glow, comet, rainbow, sparks, bubbles, stars
  Views/SignDialog.cs        drawing a new sign to record it
  Services/ScreenSpots.cs    the pointer in a screen's corner or at its edge (no hook: polled)
  Views/SpellsPage.cs        its page in HDE's settings window
src/Modules/MagicSnap/       the Magic snap module: placing windows by keys, by dragging, from a layout picker
  MagicSnapModule.cs         its commands and keys, when dragging and the picker are on, its settings page
  Models/SnapSettings.cs     the keys, when dragging and the picker are used (magicsnap.json)
  Services/Placements.cs     halves, thirds, quarters and the drag zones, as rectangles (no interface)
  Services/Screens.cs        the screens, their work areas, open edges and scale
  Services/WindowPlacer.cs   placing the window in front, cycling, putting it back
  Services/DragSnap.cs       a window dragged to an edge (WinEvents, no hook)
  Services/MaximizeHover.cs  the pointer resting on a maximize button
  Views/LayoutPicker.cs      the eight layouts to choose from
  Views/SnapPreview.cs       the outline of where a dragged window will go
  Views/SnapPage.cs          its page in HDE's settings window
src/Modules/Shell/           the Shell module: loaded only when HDE is the shell (--shell), never beside Explorer
  ShellModule.cs             starting and stopping it
  Services/ShellDuties.cs    sign-in duties, TaskbarButtonCreated, Win+D/E/R/I/P/A/N/Tab and the desktops' keys
  Services/ShellServices.cs  the system's tray icons (volume, battery…), in a process of their own
  Services/MediaKeys.cs      without Explorer: volume and media keys (Views/KeyOverlay.cs shows them)
  Services/HdeDesktops.cs    without Explorer: HDE's own virtual desktops (windows hidden per desktop)
  Services/Drives.cs         without Explorer: AutoPlay for new drives, and ejecting them
  Services/WallpaperSlideshow.cs without Explorer: Windows' wallpaper slideshow, and Spotlight
  Services/WindowSnap.cs     without Explorer: Win+arrows (FancyZones takes them first if set to)
  Services/DesktopWallpapers.cs HDE's desktops' own wallpapers, and switching per screen
  Services/LockKeys.cs       Caps Lock and Num Lock shown when pressed (raw input, no hook)
  Views/LanguageSwitcher.cs  the keyboard languages on Win+Space (Shift: back), as Explorer's switcher
  Services/WindowsNotifications.cs without Explorer: Windows' notifications, shown by HDE (ToastStore.cs reads
                             them, ToastActivation.cs answers clicks, Views/NotificationViews.cs: pop-ups and the center)
  Views/BrightnessOverlay.cs without Explorer: the brightness keys' overlay
src/Huma.CommandPalette/     HDE's extension for PowerToys' Command Palette (its own
                             program and package: HDE's page and the gardens' page, their fallback results)
tests/Huma.Tests/           unit tests of the program and the core: settings, modules, texts, windows, actions
tests/Modules/Gardens.Tests/ unit tests of the Gardens module, and of the core for now (xUnit)
  RuleEngineTests.cs         every rule condition, combining, priority, older rule lists, real files
  DesktopSetupTests.cs       the setup wizard: which kind each item is, grouping, layout
  GardenTabsTests.cs         merging gardens into tabs, splitting tabs out, copying styles
  SnappingTests.cs           snapping to edges and gardens while moving or resizing
  PortalBrowsingTests.cs     browsing inside portals, per-folder views, the live search
  IconLooksTests.cs          icon tint, the wallpaper's main color, v0.13 look settings
  ConfigModelTests.cs        defaults, tabs, pages, value ranges, moving old settings
  ConfigStoreTests.cs        saving/loading, v0.7 files, broken or empty files
  ShortcutTextTests.cs       shortcuts and typed rules as stored text
  SeeingFilesTests.cs        v0.17: new sorts, thumbnails, magic look text, defaults
  PowerToysTests.cs          v0.18: PowerToys' settings, Peek's arguments, palette links, the pipe
  PlacingAndMarkingTests.cs  v0.19: exact places, pictures, labels, schedules, desktops, new items
tests/Modules/MagicDocks.Tests/  unit tests of the Magic docks module: layout, tabs, items, look, pages, texts
tests/Modules/MagicStart.Tests/  unit tests of the Magic start module: headings, orders, new apps, search, shortcut
tests/Modules/MagicWheel.Tests/ unit tests of the magic wheel: slices' angles and rings, menus per program, usage, files
tests/Modules/MagicTabs.Tests/ unit tests of magic tabs: tabs, rules, covering a window, restoring, settings
tests/Modules/Spells.Tests/ unit tests of spells: signs' strokes, touchpad swipes and taps, corners and edges, settings, the trail's styles
tests/Modules/MagicSnap.Tests/ unit tests of magic snap: places, cycling, drag zones, keys, settings
tools/make_resx.py           generates the .resx translation files
tools/make_icon.ps1          makes the app icon from HDE's mark
tools/without-explorer.ps1   runs HDE with Explorer stopped (docs/explorer-inventory.md)
docs/explorer-inventory.md   what HDE needs Explorer for, and what replaces it
tools/spikes/                small experiments: what Windows allows docks, the tray, menus
installer/                   Windows Installer package (WiX): Package.wxs, build.ps1
```

See [ROADMAP.md](ROADMAP.md) for what's planned next.

## License

[BSD 3-Clause](LICENSE).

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

## Next up

## Organization
- [ ] Richer rules: name patterns, date ranges, file size, regex, rule priority
- [ ] Tabs inside a garden (several groups in one garden)
- [ ] Desktop pages: swipe between several full desktops of gardens
- [ ] "Peek" hotkey that brings gardens above all windows temporarily
- [ ] Search across all gardens

## Robustness
- [ ] Installer / uninstaller
- [ ] Unit tests for the rule engine and config handling
- [ ] More languages

# Roadmap

This roadmap tracks how close Jardines is to the feature set of a full desktop organizer like Fences 7.

## Done in v0.1
- [x] Fences on the desktop layer: move, resize, survive Win+D, recover after Explorer restarts
- [x] Drag and drop into, out of and between fences
- [x] Roll up a fence, and peek on hover
- [x] Folder portals with live updates
- [x] Quick-hide by double-clicking the desktop (fences and native icons)
- [x] Auto-sort rules by file type and folder
- [x] Color and opacity for each fence
- [x] Sort by name, type and date
- [x] Layout snapshots (save and restore)
- [x] Start with Windows, single instance, tray menu

## Done in v0.2
- [x] Renamed to Jardines; settings from the earlier name are imported automatically
- [x] Multi-monitor and resolution-aware layouts (positions saved per display setup)
- [x] Mixed-DPI positioning (fences placed in physical pixels per monitor)

## In progress
- [ ] Quick-hide trigger with a modifier key (Ctrl/Shift/Alt + double-click), so it doesn't clash with Directory Opus
- [ ] Crash-safe fences: keep real desktop icons visible and position them inside fences, instead of hiding files

## Next up
- [ ] **Draw to create**: right-click and drag on empty desktop to draw a new fence
- [ ] **Real shell context menu** on items (IContextMenu), so Explorer verbs work
- [ ] **Rename / delete items** inside a fence (F2 / Del)
- [ ] **Drop into portals**: copy or move files into the portal's folder
- [ ] **Item reordering** by dragging inside a fence
- [ ] **Icon overlays** (shortcut arrows, cloud status) and thumbnails for images

## Organization
- [ ] Richer rules: name patterns, date ranges, file size, regex, rule priority
- [ ] Tabs inside a fence (several groups in one fence)
- [ ] Desktop pages: swipe between several full desktops of fences
- [ ] "Peek" hotkey that brings fences above all windows temporarily
- [ ] Search across all fences

## Appearance
- [ ] Blur / acrylic backgrounds
- [ ] Custom title fonts and alignment, a title icon, hiding the title
- [ ] Icon size and label options, plus list and details views
- [ ] Snap fences to a grid, to screen edges and to each other
- [ ] Lock a fence's position and size
- [ ] Dark/light theme following Windows

## Robustness
- [ ] Settings window, as an alternative to context menus
- [ ] Installer / uninstaller that restores hidden items
- [ ] Unit tests for the rule engine and config migration

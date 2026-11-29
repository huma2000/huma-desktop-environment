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

## Done in v0.3
- [x] Quick-hide trigger with a modifier key (Ctrl/Shift/Alt + double-click), swallowed so it doesn't clash with Directory Opus
- [x] Crash-safe fences: real desktop icons are positioned inside fences (nothing is hidden any more)
- [x] Real shell context menu, rename and delete on fenced icons (they're normal desktop icons now)
- [x] Reordering icons by dragging inside a fence
- [x] Fences grow to fit their icons
- [x] Old hidden files from v0.1/v0.2 are un-hidden automatically

## Next up
- [ ] **Roll-up for standard fences**, done crash-safely (v0.3 removed it: it relied on hiding files)
- [ ] **Scrolling fences** instead of growing, for fences with many icons
- [ ] **Draw to create**: right-click and drag on empty desktop to draw a new fence
- [ ] **Drop into portals**: copy or move files into the portal's folder
- [ ] Push loose icons out of the way when a fence is moved or resized over them
- [ ] Lighter polling: react to Explorer change notifications instead of reading every icon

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
- [ ] Installer / uninstaller
- [ ] Unit tests for the rule engine and config migration

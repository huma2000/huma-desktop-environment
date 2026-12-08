# What HUMA needs Explorer for

HUMA should depend on `explorer.exe` as little as possible (see the roadmap's principles). This
is what it needs today (v0.20), what happens without it, and which version takes each part over.
Run HUMA with Explorer stopped to check it: `tools\without-explorer.ps1` (see below).

"Needs Explorer" means the running Explorer process (the shell: desktop, taskbar, notification
area). Shell code that runs inside HUMA itself (`shell32.dll`: icons, thumbnails, file operations,
the context menu) works without it.

## Jardines (the gardens)

| What | How | Without Explorer | Replaced by |
|---|---|---|---|
| Reading and moving desktop icons | Explorer's desktop view (`IFolderView` through `IShellWindows`), and its icon list window (`SysListView32` in `SHELLDLL_DefView`, in `Progman` or `WorkerW`) | No icons to organize; gardens wait and rebuild once Explorer is back | v0.30, HUMA's own desktop |
| Knowing when icons change | Accessibility events from that list window, limited to Explorer's process | Nothing to follow | v0.30 |
| Icon positions, sizes and spacing | Reading the list window across processes; the icon spacing in the user profile | No positions | v0.30 |
| Hiding icons (rolled-up gardens, tabs, pages, scrolling) | Moving icons to the parking spot below every monitor; the watchdog brings them back | Nothing hidden (the icons aren't shown either) | v0.30 (no parking needed) |
| Gardens behind the icons | Windows parented to Explorer's desktop window (`Progman` / `WorkerW`) | Behind-icons gardens can't attach; they reattach when Explorer is back | v0.30 |
| Frosted (blurred) backgrounds | The wallpaper per monitor from `IDesktopWallpaper`, a shell object | To check in the test mode: likely no wallpaper information, so no blur | v0.30 (HUMA draws the wallpaper) |
| Tray icon and balloons | `Shell_NotifyIcon`, re-added on `TaskbarCreated` | No tray icon. Settings still open by starting `Huma.exe` again | v0.23, HUMA's notification area |
| "Peek" taskbar button | A taskbar button of an always-minimized window | No button (the Peek shortcut still works) | v0.22, docks as taskbars |
| Entries in Windows' right-click menus ("Configure Jardines", "Always put files like this…", "Label") | Registry verbs Explorer shows | Not shown (they are Explorer's menus) | Gardens' own menus have the same entries |
| The real context menu on garden items | `IContextMenu` from `shell32.dll`, in HUMA's process | Works; some shell extensions may expect Explorer | Nothing to replace |
| Opening items | `ShellExecute` | Files and programs open. **Opening a folder starts `explorer.exe`, which becomes the shell again** | A file browser is out of scope; folders may open in portals or stacks |
| Virtual desktops (gardens per desktop) | Explorer's registry values, `IVirtualDesktopManager` | One desktop only | Windows owns virtual desktops; nothing to replace |
| Icons, thumbnails, file operations (portals) | `shell32.dll` in HUMA's process | Work | Nothing to replace |

## HUMA itself (the core and the program)

| What | How | Without Explorer |
|---|---|---|
| Window list (`WindowTracker`) | WinEvent hooks, `IVirtualDesktopManager` | Works; every window counts as on the one desktop |
| Actions | `ShellExecute`, `SendInput` | Work; key shortcuts that belong to Explorer (`Win+D`, `Win+E`) do nothing |
| Global shortcuts | `RegisterHotKey` | Work |
| Start with Windows | The `Run` key, which **Explorer** runs at sign-in | Not started: a replacement shell must start HUMA itself (v0.31 study) |
| Settings window, Command Palette extension | Ordinary windows; PowerToys runs on its own | Work |

## Not HUMA's, but missed without Explorer

The taskbar and Start (docks and HUMA's Start menu, v0.21 to v0.29), the notification area
(v0.23), `Win+X`, `Win+D` and the other shell shortcuts, the desktop, File Explorer windows, and
Windows' modern Alt+Tab (the older one from `win32k` takes its place).

## The test mode

`tools\without-explorer.ps1` closes Explorer the clean way (as *Exit Explorer* does from the
taskbar's Ctrl+Shift+right-click menu, so Windows doesn't restart it), starts HUMA if it isn't
running, waits until you press Enter, and starts Explorer again, also if something fails. HUMA's
log (`%APPDATA%\HUMA\huma.log`) collects what went wrong in the meantime; the script shows what
was added to it.

Save your work first: the taskbar and desktop are gone until Enter is pressed. If anything goes
wrong, Ctrl+Shift+Esc opens Task Manager, and *Run new task* → `explorer.exe` brings Explorer
back.

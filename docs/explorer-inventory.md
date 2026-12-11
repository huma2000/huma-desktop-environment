# What HDE needs Explorer for

HDE should depend on `explorer.exe` as little as possible (see the roadmap's principles). This
is what it needs today (v0.23), what happens without it, and which version takes each part over.
Run HDE with Explorer stopped to check it: `tools\without-explorer.ps1` (see below).

"Needs Explorer" means the running Explorer process (the shell: desktop, taskbar, notification
area). Shell code that runs inside HDE itself (`shell32.dll`: icons, thumbnails, file operations,
the context menu) works without it.

## Jardines (the gardens)

| What | How | Without Explorer | Replaced by |
|---|---|---|---|
| Reading and moving desktop icons | Explorer's desktop view (`IFolderView` through `IShellWindows`), and its icon list window (`SysListView32` in `SHELLDLL_DefView`, in `Progman` or `WorkerW`) | No icons to organize; gardens wait and rebuild once Explorer is back | v0.30, HDE's own desktop |
| Knowing when icons change | Accessibility events from that list window, limited to Explorer's process | Nothing to follow | v0.30 |
| Icon positions, sizes and spacing | Reading the list window across processes; the icon spacing in the user profile | No positions | v0.30 |
| Hiding icons (rolled-up gardens, tabs, pages, scrolling) | Moving icons to the parking spot below every monitor; the watchdog brings them back | Nothing hidden (the icons aren't shown either) | v0.30 (no parking needed) |
| Gardens behind the icons | Windows parented to Explorer's desktop window (`Progman` / `WorkerW`) | Behind-icons gardens can't attach; they reattach when Explorer is back | v0.30 |
| Frosted (blurred) backgrounds | The wallpaper per monitor from `IDesktopWallpaper`, a shell object | To check in the test mode: likely no wallpaper information, so no blur | v0.30 (HDE draws the wallpaper) |
| Tray icon and balloons | `Shell_NotifyIcon`, re-added on `TaskbarCreated` | With a dock's notification area (v0.23) the icon is on the dock; otherwise none. Settings still open by starting `Huma.exe` again | Done: HDE's notification area (v0.23) |
| "Peek" taskbar button | A taskbar button of an always-minimized window | No taskbar button; a dock showing open windows lists it (v0.22) | Done: docks as taskbars |
| Entries in Windows' right-click menus ("Configure Jardines", "Always put files like this…", "Label") | Registry verbs Explorer shows | Not shown (they are Explorer's menus) | Gardens' own menus have the same entries |
| The real context menu on garden items | `IContextMenu` from `shell32.dll`, in HDE's process | Works; some shell extensions may expect Explorer | Nothing to replace |
| Opening items | `ShellExecute` | Files and programs open. **Opening a folder starts `explorer.exe`, which becomes the shell again** | A file browser is out of scope; folders may open in portals or stacks |
| Virtual desktops (gardens per desktop) | Explorer's registry values, `IVirtualDesktopManager` | One desktop only | Windows owns virtual desktops; nothing to replace |
| Icons, thumbnails, file operations (portals) | `shell32.dll` in HDE's process | Work | Nothing to replace |

## HDE itself (the core and the program)

| What | How | Without Explorer |
|---|---|---|
| Window list (`WindowTracker`) | WinEvent hooks, `IVirtualDesktopManager`; windows asking for attention from the shell hook (`RegisterShellHookWindow`, `HSHELL_FLASH`), a `user32` feature | Works; every window counts as on the one desktop. The shell hook is `user32`'s, so flashing should still be seen (to check in the test mode) |
| Docks' open windows | The window list, app IDs (`SHGetPropertyStoreForWindow`), icons (`WM_GETICON`, the Start menu's list of apps), live previews (DWM thumbnails) | Work: none of it is Explorer's (the apps list is `shell32`'s) |
| Actions | `ShellExecute`, `SendInput` | Work; key shortcuts that belong to Explorer (`Win+D`, `Win+E`) do nothing |
| Global shortcuts | `RegisterHotKey` | Work |
| Start with Windows | The `Run` key, which **Explorer** runs at sign-in | Not started: a replacement shell must start HDE itself (v0.31 study) |
| Settings window, Command Palette extension | Ordinary windows; PowerToys runs on its own | Work |
| Widgets (v0.24) | The clock; Core Audio (`IMMDeviceEnumerator`, `IAudioEndpointVolume`, audio sessions; choosing the device through the undocumented `IPolicyConfig` Windows' settings use); the network adapters' counters (`System.Net.NetworkInformation`); the disks' performance counters (PDH); `GlobalMemoryStatusEx`, `GetSystemTimes`, `GetSystemPowerStatus`; full screen from `SHQueryUserNotificationState` | Work: none of it is Explorer's. Their links open Windows' Settings and Task Manager, which don't need Explorer either |
| Docks' notification area (v0.23) | A hidden window of the tray's class (`Shell_TrayWnd`) kept in front of Explorer's, where programs' `Shell_NotifyIcon` calls arrive; every message passed on to Explorer | Works: HDE's window is the tray. Balloons aren't shown yet (Explorer shows them as notifications while it runs); appbar questions (`SHAppBarMessage`) go unanswered until HDE replaces Explorer (v0.31 study) |
| Hiding Explorer's taskbar (v0.25) | `ShowWindow` on Explorer's `Shell_TrayWnd` / `Shell_SecondaryTrayWnd`; the screen's work area widened with `SPI_SETWORKAREA` **without** `SPIF_SENDCHANGE` (announced, Explorer shows its taskbar again and takes the band back); a WinEvent hook (`EVENT_OBJECT_SHOW`) on Explorer, `WM_SETTINGCHANGE`, `WM_DISPLAYCHANGE` and `TaskbarCreated` to do it again; a check every few seconds | Needs Explorer (it's Explorer's taskbar). Tested on build 29716. The user's settings (auto-hide, `StuckRects3`) never change. Given back on stop, crash (exit handlers and a `--docks-watchdog` process), next start, `--exit` and uninstall; a marker file (`%APPDATA%\HUMA\Docks\taskbar-hidden`) says it's hidden. Not holding on a build: given back and not tried again until Windows updates |
| Start menu (v0.26) | The apps from `shell:AppsFolder` and the settings from the *All Tasks* folder, both enumerated through `shell32` (`IShellItem`, `BHID_EnumItems`), opened by `ShellExecute` (settings by their item IDs); files from Windows Search's index (`Search.CollatorDSO`, a service, not Explorer). The Windows key alone: a low-level keyboard hook sends a dummy key (`0xFF`) before Win's release, so Windows' Start (`StartMenuExperienceHost`) doesn't open | Work: none of it is Explorer's. Windows' Start needs Explorer; HDE's doesn't. In elevated programs the key opens Windows' Start (the hook doesn't see their keys) |
| Taskbar shortcuts (v0.25) | Explorer registers Win+number, Win+T and Win+B, so `RegisterHotKey` can't take them: a low-level keyboard hook (`WH_KEYBOARD_LL`, on its own thread) catches them while a dock hides the taskbar, and sends a dummy key (`0xFF`) so Win's release doesn't open Start. An empty `SendInput` lets the dock come to the front (Windows' foreground lock) | Without Explorer nobody owns them (they could be registered). Windows doesn't send the hook keys typed into elevated programs unless HDE is elevated (or `uiAccess`, with signing) |

## What only Explorer's taskbar receives

Programs talk to the taskbar through `ITaskbarList3` and jump lists. These calls go to Explorer,
not to every window list, so docks (v0.22) can't show them all. Found out for v0.22:

| What | How it travels | Can HDE get it? |
|---|---|---|
| Flashing for attention | The shell hook (`HSHELL_FLASH`), sent to every window registered with `RegisterShellHookWindow` | **Yes, done (v0.22):** the app turns amber on docks until the window comes forward |
| Progress bars (`SetProgressValue`, `SetProgressState`) | `ITaskbarList3` (in the program's process) posts messages to the window named by the `TaskbandHWND` property of the taskbar window (`Shell_TrayWnd`): `WM_USER+64` (value; the window in `wParam`, the value in `lParam`) and `WM_USER+65` (state). Undocumented; ManagedShell (Cairo, RetroBar) relies on it | **Yes, optional (v0.22):** with Settings → Docks → *Show programs' progress and badges*, HDE points `TaskbandHWND` at a window of its own, keeps what it reads and passes every message on to Explorer's `MSTaskSwWClass` window (sent ones sent, posted ones posted), and puts Explorer's window back when it stops (or, after a crash, at its next start). A program reads the property once, when it gets ready to talk to the taskbar, and keeps the answer: only what programs get ready while HDE runs comes to it, and if HDE is stopped abruptly those programs' messages are lost (Explorer's taskbar too) until they're restarted |
| Badges (`SetOverlayIcon`) | The same way: `WM_USER+79` (icon, sent: copied at once) and `WM_USER+85` (its description) | As progress bars (v0.22) |
| Thumbnail toolbar buttons (`ThumbBarAddButtons`…), custom thumbnails and clips (`SetThumbnailClip`, `DwmSetIconicThumbnail`) | The same messages (`WM_USER+76` to `+81`), whose data stays in the program's memory or in Explorer's | **No:** the button data isn't in the message; even ManagedShell only logs them. Previews show the live window instead |
| Jump list: Recent and Frequent | Kept by Windows per app ID; read with `IApplicationDocumentLists` (`SetAppID` with the app's ID, then `GetList`), documented | **Yes, done (v0.22):** an app's dock menu lists its Recent ones (or Frequent ones). Many programs (Office, VS Code, Notepad) keep theirs in custom categories instead, which can't be read. Programs without an app ID of their own use the one Windows makes from their path (`{known folder}\…\app.exe`); the IDs programs set for all their windows are asked of Windows' (undocumented) `IApplicationResolver`, as the taskbar does |
| Jump list: Tasks and custom categories | Written by the program (`ICustomDestinationList`) to `%APPDATA%\Microsoft\Windows\Recent\CustomDestinations`, in an undocumented format | **From the file (v0.33):** no API reads them back; HDE reads the undocumented file (named by a CRC-64 of the app ID), and shows nothing when it can't |
| Jump list: items pinned by the user | Explorer's own data (`AutomaticDestinations`, undocumented) | **No** |
| `TaskbarButtonCreated` (programs wait for it before calling `ITaskbarList3`) | Sent by Explorer's taskbar to each new window | Not needed while Explorer runs (also with its taskbar hidden, v0.25: it still sends it); without Explorer (v0.31) HDE must send it, as ManagedShell does |

## How HDE's notification area works (v0.23)

Programs add, change and remove their icons with `Shell_NotifyIcon`, which sends `WM_COPYDATA` to
the first top-level window of class `Shell_TrayWnd` it finds. The data is a signature
(`0x34753423`), the call (`NIM_ADD` 0, `NIM_MODIFY` 1, `NIM_DELETE` 2, `NIM_SETFOCUS` 3,
`NIM_SETVERSION` 4) and `NOTIFYICONDATA` with 32-bit window and icon handles (956 bytes, the
same from 32- and 64-bit programs). `Shell_NotifyIconGetRect` asks the same window where an icon
is (`WM_COPYDATA` 3), in two halves: its top-left corner, then its width and height.

- **Beside Explorer.** HDE keeps a hidden window of that class in front of Explorer's, checking
  ten times a second (Explorer's taskbar comes forward when it's clicked), and as big and where
  Explorer's is, for programs that read the taskbar's place from it. HDE reads each call, then
  passes it, and every other message the tray gets (appbars, `WM_COMMAND`, `WM_USER` messages), on
  to Explorer and returns Explorer's answer. Explorer's taskbar keeps every icon, so nothing needs
  undoing when HDE stops: programs simply find Explorer's window first again. Started, HDE sends
  the `TaskbarCreated` broadcast, as Explorer does when it restarts, and programs add their icons
  again (Explorer turns down the copies it has). When Explorer restarts, HDE's window comes back in
  front and asks again. ManagedShell (Apache 2.0) was studied for this; it takes Explorer's place
  instead of standing beside it, and no code was copied.
- **Clicks** go to the program the way Explorer sends them: `WM_MOUSEMOVE`, the button's down and
  up, then `NIN_SELECT` or `WM_CONTEXTMENU` (version 3 and 4), `NIN_POPUPOPEN`/`NIN_POPUPCLOSE`
  (version 4 programs that show their own popup); version 4 gets the place in `wParam` and the
  event with the icon's number in `lParam`. HDE lets the program come forward
  (`AllowSetForegroundWindow`) to show its menu or window.
- **Its own thread.** Programs wait for the tray's answer, so the window runs its own message loop:
  HDE busy on screen never keeps them waiting. A separate process isn't needed: if HDE stops or
  crashes its window goes, and programs find Explorer's, which has every icon.
- **What it trusts.** Any program can send to the tray, so HDE reads at most 4 KB of a call,
  keeps at most 512 icons (64 per window), copies icons at most 64 pixels a side and refuses
  handles that aren't icons. Windows keeps messages from lower-integrity (sandboxed) programs out;
  HDE lets them in only when it runs as administrator, as Explorer does, so ordinary programs can
  still reach it. `TaskbarCreated` asks programs for their icons again only when Explorer's taskbar
  window is a new one. Progress and badges follow the same rules.
- **Not handled yet:** balloons (`NIF_INFO`) are shown by Explorer as notifications while it runs,
  also with its taskbar hidden (v0.25); HDE must show them without Explorer (v0.31 study).

## Not HDE's, but missed without Explorer

The taskbar and Start (docks and HDE's Start menu, v0.21 to v0.26), the notification area
(v0.23), `Win+X`, `Win+D` and the other shell shortcuts, the desktop, File Explorer windows, and
Windows' modern Alt+Tab (the older one from `win32k` takes its place).

## The test mode

`tools\without-explorer.ps1` closes Explorer the clean way (as *Exit Explorer* does from the
taskbar's Ctrl+Shift+right-click menu, so Windows doesn't restart it), starts HDE if it isn't
running, waits until you press Enter, and starts Explorer again, also if something fails. HDE's
log (`%APPDATA%\HUMA\huma.log`) collects what went wrong in the meantime; the script shows what
was added to it.

Save your work first: the taskbar and desktop are gone until Enter is pressed. If anything goes
wrong, Ctrl+Shift+Esc opens Task Manager, and *Run new task* → `explorer.exe` brings Explorer
back.

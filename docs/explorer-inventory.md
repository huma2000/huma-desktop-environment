# What HDE needs Explorer for

HDE should depend on `explorer.exe` as little as possible (see the roadmap's principles). This
is what it needed at v0.23, what happens without it, and which version took each part over (updated for v0.32, which adds [HDE as the shell](#hde-as-the-shell-v032)).
Run HDE with Explorer stopped to check it: `tools\without-explorer.ps1` (see below).

"Needs Explorer" means the running Explorer process (the shell: desktop, taskbar, notification
area). Shell code that runs inside HDE itself (`shell32.dll`: icons, thumbnails, file operations,
the context menu) works without it.

## Gardens

| What | How | Without Explorer | Replaced by |
|---|---|---|---|
| Reading and moving desktop icons | Explorer's desktop view (`IFolderView` through `IShellWindows`), and its icon list window (`SysListView32` in `SHELLDLL_DefView`, in `Progman` or `WorkerW`) | No icons to organize; gardens wait and rebuild once Explorer is back | Done: HDE's own desktop (v0.31) draws the items itself; Explorer's view is only asked to turn its icons off |
| Knowing when icons change | Accessibility events from that list window, limited to Explorer's process | Nothing to follow | Done (v0.31): HDE's desktop watches the folders |
| Icon positions, sizes and spacing | Reading the list window across processes; the icon spacing in the user profile | No positions | Done (v0.31): HDE keeps its own cells |
| Hiding icons (rolled-up gardens, tabs, pages, scrolling) | Moving icons to the parking spot below every monitor; the watchdog brings them back | Nothing hidden (the icons aren't shown either) | Done (v0.31): nothing to park |
| Gardens behind the icons | Windows parented to Explorer's desktop window (`Progman` / `WorkerW`) | Behind-icons gardens can't attach; they reattach when Explorer is back | v0.31 with *Drawn by HDE*: gardens draw their items, nothing to attach behind |
| Frosted (blurred) backgrounds | The wallpaper per monitor from `IDesktopWallpaper`, a shell object | To check in the test mode: likely no wallpaper information, so no blur | Partly (v0.31): a page's own wallpaper is drawn by HDE; Windows' wallpaper is still read from `IDesktopWallpaper` |
| Tray icon and balloons | `Shell_NotifyIcon`, re-added on `TaskbarCreated` | With a dock's notification area (v0.23) the icon is on the dock; otherwise none. Settings still open by starting `Huma.exe` again | Done: HDE's notification area (v0.23) |
| "Peek" taskbar button | A taskbar button of an always-minimized window | No taskbar button; a dock showing open windows lists it (v0.22) | Done: docks as taskbars |
| Entries in Windows' right-click menus ("Configure Gardens", "Always put files like this…", "Label") | Registry verbs Explorer shows | Not shown (they are Explorer's menus) | Gardens' own menus have the same entries |
| The real context menu on garden items | `IContextMenu` from `shell32.dll`, in HDE's process | Works; some shell extensions may expect Explorer | Nothing to replace |
| Opening items | `ShellExecute` | Files and programs open. **Opening a folder starts `explorer.exe`, which becomes the shell again** | A file browser is out of scope; folders may open in portals or stacks |
| Virtual desktops (gardens per desktop) | Explorer's registry values, `IVirtualDesktopManager` | One desktop only | Windows owns virtual desktops; nothing to replace |
| Icons, thumbnails, file operations (portals) | `shell32.dll` in HDE's process | Work | Nothing to replace |

## HDE itself (the core and the program)

| What | How | Without Explorer |
|---|---|---|
| Window list (`WindowTracker`) | WinEvent hooks, `IVirtualDesktopManager`; windows asking for attention from the shell hook (`RegisterShellHookWindow`, `HSHELL_FLASH`), a `user32` feature | Works; every window counts as on the one desktop. The shell hook is `user32`'s, so flashing should still be seen (to check in the test mode) |
| Docks' open windows | The window list, app IDs (`SHGetPropertyStoreForWindow`), icons (`WM_GETICON`, the Start menu's list of apps), live previews (DWM thumbnails) | Work: none of it is Explorer's (the apps list is `shell32`'s) |
| Actions | `ShellExecute`, `SendInput` | Work; key shortcuts that belong to Explorer do nothing, except where HDE as the shell takes them (v0.32: Win+D, Win+E, Win+R, Win+I; Start's Win+X menu, v0.33) |
| Global shortcuts | `RegisterHotKey` | Work |
| Start with Windows | The `Run` key, which **Explorer** runs at sign-in | Not started by Explorer: as the shell (v0.32) Windows starts HDE, and HDE starts the `Run`/`RunOnce` keys' and Startup folders' programs |
| Settings window, Command Palette extension | Ordinary windows; PowerToys runs on its own | Work |
| Widgets (v0.24) | The clock; Core Audio (`IMMDeviceEnumerator`, `IAudioEndpointVolume`, audio sessions; choosing the device through the undocumented `IPolicyConfig` Windows' settings use); the network adapters' counters (`System.Net.NetworkInformation`); the disks' performance counters (PDH); `GlobalMemoryStatusEx`, `GetSystemTimes`, `GetSystemPowerStatus`; full screen from `SHQueryUserNotificationState` | Work: none of it is Explorer's. Their links open Windows' Settings and Task Manager, which don't need Explorer either |
| Docks' notification area (v0.23) | A hidden window of the tray's class (`Shell_TrayWnd`) kept in front of Explorer's, where programs' `Shell_NotifyIcon` calls arrive; every message passed on to Explorer | Works: HDE's window is the tray. Balloons: shown by HDE when there's no Explorer (v0.32), else by Explorer as notifications. Appbar questions (`SHAppBarMessage`) from other programs go unanswered without Explorer; HDE's own docks set the work area themselves (v0.32) |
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
| Thumbnail toolbar buttons (`ThumbBarAddButtons`…), custom thumbnails and clips (`SetThumbnailClip`, `DwmSetIconicThumbnail`) | The same messages (`WM_USER+76` to `+81`), whose data stays in the program's memory or in Explorer's | **Buttons: yes (v0.34).** A spike (2026-12-12) found `WM_USER+76` (add) and `+77` (update) sent with a shared-memory handle: the count, then each `THUMBBUTTON` with a 32-bit icon handle (540 bytes). The handle is the program's: `SHLockShared` with the program's process ID borrows it, and the program frees it once the message returns. HDE reads them, shows them under the docks' previews and clicks them as Explorer does (`WM_COMMAND`, `THBN_CLICKED`), and passes the message on to Explorer unchanged, which reads it the same way. Image-list buttons (`+78`) and custom thumbnails and clips: not read |
| Jump list: Recent and Frequent | Kept by Windows per app ID; read with `IApplicationDocumentLists` (`SetAppID` with the app's ID, then `GetList`), documented | **Yes, done (v0.22):** an app's dock menu lists its Recent ones (or Frequent ones). Many programs (Office, VS Code, Notepad) keep theirs in custom categories instead, which can't be read. Programs without an app ID of their own use the one Windows makes from their path (`{known folder}\…\app.exe`); the IDs programs set for all their windows are asked of Windows' (undocumented) `IApplicationResolver`, as the taskbar does |
| Jump list: Tasks and custom categories | Written by the program (`ICustomDestinationList`) to `%APPDATA%\Microsoft\Windows\Recent\CustomDestinations`, in an undocumented format | **From the file (v0.33):** no API reads them back; HDE reads the undocumented file (named by a CRC-64 of the app ID), and shows nothing when it can't |
| Jump list: items pinned by the user | Explorer's own data (`AutomaticDestinations`, undocumented) | **From the file (v0.34):** an OLE compound file named like the custom one; its `DestList` stream gives each entry's pin order, and the entry's stream is a shortcut. Shown first in the app's dock menu, beside Explorer too; nothing when the file can't be read |
| `TaskbarButtonCreated` (programs wait for it before calling `ITaskbarList3`) | Sent by Explorer's taskbar to each new window | Not needed while Explorer runs (also with its taskbar hidden, v0.25: it still sends it); **as the shell (v0.32) HDE sends it** to each new taskbar window, as ManagedShell does, and progress and badges go to HDE's own tray window |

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
- **Balloons** (`NIF_INFO`) are shown by Explorer as notifications while it runs, also with its
  taskbar hidden (v0.25). Without Explorer (v0.32) HDE shows them itself: a note in the main
  screen's corner that never takes the focus, telling the program `NIN_BALLOONSHOW`, then
  `NIN_BALLOONUSERCLICK`, `NIN_BALLOONTIMEOUT` or `NIN_BALLOONHIDE` as Explorer does
  (`BalloonToast.cs`).

## Not HDE's, but missed without Explorer

The taskbar and Start (docks and HDE's Start menu, v0.21 to v0.26), the notification area
(v0.23), `Win+X` (HDE's own, v0.33), `Win+D` and the other shell shortcuts (as the shell, v0.32),
the desktop (HDE's own, v0.31), File Explorer windows (Explorer still opens them as a file
manager), and Windows' modern Alt+Tab (the older one from `win32k` takes its place).

## HDE as the shell (v0.32)

Settings → HDE → *HDE as this account's shell (experimental)* writes the per-user
`HKCU\Software\Microsoft\Windows NT\CurrentVersion\Winlogon\Shell` value (`"…\Huma.exe" --shell`).
From the next sign-in Windows starts HDE instead of Explorer for that account only. Switching it
off, or uninstalling HDE, deletes the value (only if it names `Huma.exe`). Opening a folder still
starts `explorer.exe`; because it isn't the shell then, Windows runs it as a file manager only
(no taskbar, no desktop).

**What HDE does in Explorer's place** (`ShellMode.cs`, `StartupPrograms.cs`):

| Explorer's duty | HDE as the shell |
|---|---|
| Telling sign-in the shell is ready | Sets the `msgina: ShellReadyEvent` and `ShellDesktopSwitchEvent` events it can open |
| Starting the startup programs | The machine's `Run` keys (64- and 32-bit), the user's `Run` and `RunOnce` (whose entries it deletes), and both Startup folders; leaves out what Task Manager's *Startup apps* turned off (`StartupApproved`: odd first byte) and HDE's own entry. Once per sign-in (a volatile registry key, gone at sign-out), so restarting HDE doesn't start them again; 250 ms apart |
| `TaskbarButtonCreated` | Sent once to each new window a taskbar would show (programs wait for it before reporting progress) |
| Progress and badges (`TaskbandHWND`) | The property is put on HDE's own tray window, so docks still show them (with Settings → Docks → *Show programs' progress and badges*) |
| The tray window and balloons | HDE's notification area is the only `Shell_TrayWnd`; balloons are shown by HDE (`BalloonToast.cs`) |
| The system's tray icons | Volume, battery, *Safely remove hardware*, Bluetooth and Windows Security started by HDE in a helper process (v0.34, `ShellServices.cs`) |
| Volume and media keys | Answered from the shell hook, with HDE's overlay (v0.34, `MediaKeys.cs`) |
| Alt+Tab and Win+Tab | HDE's switcher with live pictures (v0.34, `TaskSwitcher.cs`) |
| Wallpaper slideshow | HDE changes the picture at Windows' interval from its folder (v0.34, `WallpaperSlideshow.cs`); Spotlight not yet |
| AutoPlay and ejecting drives | HDE's pop-up following the AutoPlay setting, with *Open folder* and *Eject* (v0.34, `Drives.cs`) |
| Virtual desktops (Win+Ctrl+D, F4, arrows) | HDE's own: windows hidden and shown per desktop (v0.34, `HdeDesktops.cs`) |
| Win+arrows (Snap) | HDE's halves, maximize and minimize (v0.34, `WindowSnap.cs`); FancyZones' zones when it overrides Snap |
| Brightness keys' overlay | HDE's overlay from Windows' brightness reports (v0.34, `BrightnessOverlay.cs`) |
| Quick settings (Win+A) | HDE's panel: volume, output, brightness, Wi-Fi, battery, links to Settings (v0.34, `QuickSettings.cs`) |
| Notifications and the notification center | Read from Windows' database, shown as HDE's pop-ups and in its center (Win+N); clicks activate the program (v0.34, `WindowsNotifications.cs`) |
| App bars (docks' and other programs') | `SHAppBarMessage` goes to the first `Shell_TrayWnd`, which is HDE's. Docks reserve directly; other programs' bars are answered by HDE's tray window (v0.34, `TrayService.AppBars.cs`). Each screen's work area is set by HDE (`WorkAreas.cs`, `SPI_SETWORKAREA`), band by band in the order they asked, each at most half of what's left; bars are told when their band moves or a program goes full screen |
| Win+D, Win+E, Win+R, Win+I | Registered by HDE (nobody owns them without Explorer): show the desktop and back, a file manager window, HDE's Start search (which runs what's typed), Windows' Settings |
| Win+X | HDE's own menu (Start module, v0.33) |
| Start | HDE's Start menu (v0.26); Windows' Start needs Explorer |
| The desktop | HDE's own (v0.31) |

**What's missing without Explorer** (Windows hosts these in Explorer's process, with no public
way for another shell to provide them; how HDE can give each back is in
[without-explorer-plan.md](without-explorer-plan.md)):

- Windows' virtual desktops: they're Explorer's (`twinui.pcshell.dll` in `explorer.exe`; DWM only
  cloaks the windows of other desktops when the shell asks), so the API (`IVirtualDesktopManager`)
  answers only while Explorer runs. HDE's own desktops replace them since v0.34, and gardens,
  widgets and the radial menu follow them.
- Switches with no public API: airplane mode as one switch, night light, energy saver (HDE's quick
  settings open Settings for them). Notifications, their center and quick settings are HDE's
  since v0.34.
- Custom previews and clips (`DwmSetIconicThumbnail`); thumbnail buttons are read since v0.34.
- Snap layouts' flyout (Alt+Tab, Win+Tab and Win+arrows are HDE's since v0.34; FancyZones, with
  "Override Windows Snap" on, takes Win+arrows first), the
  Win+number shortcuts' Explorer handling (docks catch them only while hiding Explorer's taskbar:
  to check without Explorer).
- Display and session events reach every program from Windows itself (`WM_DISPLAYCHANGE`,
  `WM_WTSSESSION_CHANGE`, `WM_SETTINGCHANGE`), so nothing needs replacing there.

**Trying it (in a test account, not your own):**

1. Create a local standard account, sign in to it once with Explorer, and install or copy HDE
   there.
2. In that account, Settings → HDE → turn on *HDE as this account's shell* (it asks first).
3. Sign out and back in: HDE starts instead of Explorer. Add a dock with a notification area,
   open a folder (Explorer opens it as a window only), try the shortcuts and a program's balloon.
4. To go back: switch it off and sign out. If HDE keeps crashing, its guard (`ShellGuard.cs`)
   gives the place back by itself. By hand: Ctrl+Alt+Delete → Task Manager → *Run new task* →
   `"C:\Program Files\HUMA\Huma.exe" --explorer` (`explorer.exe` alone only opens a folder window
   while the value names HDE), or uninstall HDE, which deletes the value too. From another account an administrator can also delete the value with
   `reg delete "HKU\<the account's SID>\Software\Microsoft\Windows NT\CurrentVersion\Winlogon" /v Shell`.

**Decision (v0.32):** HDE stays beside Explorer by default. Running as the shell is an
experimental, opt-in mode per account, for those who want it and accept the gaps above (virtual
desktops, notification center, quick settings, toasts). It isn't the default because Windows keeps
those features inside Explorer with no supported way to replace them. It is revisited if Windows
gives other shells a way to host them.

## The test mode

`tools\without-explorer.ps1` closes Explorer the clean way (as *Exit Explorer* does from the
taskbar's Ctrl+Shift+right-click menu, so Windows doesn't restart it), starts HDE if it isn't
running, waits until you press Enter, and starts Explorer again, also if something fails. HDE's
log (`%APPDATA%\HUMA\huma.log`) collects what went wrong in the meantime; the script shows what
was added to it.

Save your work first: the taskbar and desktop are gone until Enter is pressed. If anything goes
wrong, Ctrl+Shift+Esc opens Task Manager, and *Run new task* → `explorer.exe` brings Explorer
back.

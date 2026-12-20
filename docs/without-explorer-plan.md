# Everything Explorer gave, without Explorer

v0.32 made HDE able to run as the shell. Some features then go missing, because Windows hosts
them inside `explorer.exe` (see [explorer-inventory.md](explorer-inventory.md#hde-as-the-shell-v032)).
This is how HDE can give each one back. Findings are from 2026-12-12, on build 29716.

Ratings:
- **Effort:** S (days), M (a week or two), L (more).
- **Footing:** *documented* (a public API), *undocumented* (works, but may change),
  *to check* (unknown until tried in the test account).

## Checked so far

- **Windows' notifications can be read by an unpackaged program.** On this PC,
  `UserNotificationListener.GetAccessStatus()` answered *Allowed*, and `GetNotificationsAsync`
  listed them. Only the count was read.
- **New notifications can't be followed live without package identity.** Subscribing to
  `NotificationChanged` fails with `0x80070490`. Until HDE has identity, it has to poll; a sparse
  package needs signing (v1.0).
- **The system tray icons are Explorer's shell service objects.** The list is
  `HKLM\…\Explorer\ShellServiceObjects`. On this PC it includes:
  - volume: `SndVolSSO.dll`
  - power and battery: `pwsso.dll`
  - *Safely remove hardware*: `stobject.dll`
  - Bluetooth: `bthprops.cpl`
  - Windows Security: `hcproviders.dll`
  - Sync Center, offline files, and others

  Explorer creates each one and tells it to start (`IOleCommandTarget::Exec` with
  `CGID_ShellServiceObject`). The icons are ordinary `Shell_NotifyIcon` calls.
- **Volume keys and toasts stop working without Explorer.** Other shells' users report it
  (LaunchBox as the shell, Toastify under a custom shell, kiosks). Explorer is what answers both.

## Plan, most missed first

### 1. Other programs' app bars (M, documented)
`SHAppBarMessage` sends `WM_COPYDATA` (`dwData` 0) to the first `Shell_TrayWnd`. Without
Explorer, that window is HDE's tray window.

- **What arrives:** the message, an `APPBARDATA` with 32-bit handles, a shared-memory handle and
  the sender's process ID. Answers to `ABM_QUERYPOS`, `ABM_SETPOS` and `ABM_GETTASKBARPOS` go back
  through that shared memory (`SHLockShared`). ManagedShell does the same.
- **What HDE adds:**
  - an app bar server in `TrayService`, handling `ABM_NEW`, `REMOVE`, `QUERYPOS`, `SETPOS`,
    `GETSTATE`, `GETTASKBARPOS`, `ACTIVATE`, `WINDOWPOSCHANGED` and `GET`/`SETAUTOHIDEBAR(EX)`;
  - each bar's band in `WorkAreas`, beside the docks';
  - `ABN_POSCHANGED`, `ABN_STATECHANGE` and `ABN_FULLSCREENAPP` sent to the bars;
  - for `ABM_GETTASKBARPOS`, the main dock's rectangle.

### 2. Volume, media and brightness keys (S–M, documented)
- **How the keys arrive:** a key no window handles becomes `WM_APPCOMMAND`, which
  `DefWindowProc` passes to the shell hook as `HSHELL_APPCOMMAND` (12). HDE's `WindowTracker`
  already has a shell hook window; it only needs to answer.
- **Volume** (up, down, mute; microphone mute): through Core Audio, which the widgets already use.
- **Media** (play/pause, next, previous, stop): through
  `GlobalSystemMediaTransportControlsSessionManager`, which works unpackaged.
- **On-screen display:** HDE's own volume and media display, with the playing track and its
  buttons.
- **Brightness:** the keys change it in firmware, so only the display is missing. HDE watches
  `WmiMonitorBrightnessEvent` and shows its own. (Done in v0.34 with the power-setting report
  `GUID_VIDEO_CURRENT_MONITOR_BRIGHTNESS` instead: no WMI.)
- **Only without Explorer:** while Explorer runs, it answers these keys itself.

### 3. The system tray icons (S spike, then S; undocumented)
- **The idea:** start Explorer's shell service objects in HDE's process when it is the shell.
  Their icons land in HDE's notification area: volume, battery, *Safely remove hardware*,
  Bluetooth, Windows Security.
- **The spike:** try them one at a time in the test account, never beside Explorer, where they
  would add second copies to Explorer's tray. Some may expect Explorer's internals. Those are
  left out and covered by HDE's own widgets instead.
- **Network:** the network icon is Explorer's own, not a service object. HDE's network widget
  covers it, and item 5 adds the Wi-Fi list.

### 4. Notifications and the notification center (done in v0.34, reading Windows' database)
- **Reading:** `UserNotificationListener` (checked above). Poll every second or two, and also
  look again when `%LOCALAPPDATA%\Microsoft\Windows\Notifications\wpndatabase.db-wal` changes.
  With identity (v1.0, a sparse package), use the `NotificationChanged` event instead.
- **Showing:**
  - HDE's own toasts: app name and icon, title, text, image;
  - a notification center listing them, with *Do not disturb* (HDE's own, since HDE is the one
    showing them);
  - clearing a notification uses `RemoveNotification`, which removes it from Windows' list too.
- **Clicking:** the listener gives the content but not the launch arguments. Those are in the
  toast's XML in `wpndatabase.db` (undocumented, SQLite, read-only).
  - Desktop programs are activated as Windows does it: `INotificationActivationCallback` on the
    program's `ToastActivatorCLSID`, read from its Start shortcut, with the arguments and any
    text typed.
  - Packaged apps: protocol activation, or `IApplicationActivationManager`.
  - Without arguments: start the app by its AppUserModelID.
- **To check:**
  - that Windows still accepts and stores toasts when no shell is showing them;
  - Windows' own toasts (low battery, updates), which should arrive the same way.

### 5. Quick settings (M–L, piece by piece)
One panel opened from a dock button and Win+A. Each control can ship on its own:

| Control | How | Footing |
|---|---|---|
| Volume, output device, microphone | Core Audio, `IPolicyConfig` (the widgets have them) | done |
| Wi-Fi on/off, networks, connect | `Windows.Devices.WiFi` / Native Wifi (`WlanScan`, `WlanConnect`); names need location consent on Windows 11 | documented |
| Bluetooth on/off | `Windows.Devices.Radios` | documented |
| Airplane mode | each radio off through `Radios`; the single switch is undocumented (`IRadioManager`) | partly |
| Brightness | WMI `WmiMonitorBrightnessMethods` (built-in screens), DDC/CI `SetMonitorBrightness` (external ones) | documented |
| Night light | its state in the CloudStore registry blob | undocumented |
| Energy saver | powrprof's overlay scheme | undocumented |
| Mobile hotspot | `NetworkOperatorTetheringManager` | documented |
| Project (Win+P) | `DisplaySwitch.exe` | documented |
| Cast | `ProjectionManager` / Miracast; else Settings' page | to check |
| Accessibility | Magnifier, Narrator, on-screen keyboard started; contrast through `SystemParametersInfo` | documented |
| Keyboard layout | `ActivateKeyboardLayout`; Win+Space ownership to check | documented |

### 6. Alt+Tab and Win+Tab (M, documented)
- **Without Explorer**, the old `win32k` Alt+Tab is used, and Task view is gone.
- **Alt+Tab:** HDE's own switcher of live DWM thumbnails, like the docks' previews, on the
  existing low-level keyboard hook.
- **Win+Tab:** an overview of every window, plus the desktops from item 8.
- **Only as the shell**, unless asked for: an option to use it beside Explorer too.

### 7. The remaining Win+key shortcuts (S each)
Nobody owns these without Explorer, so HDE registers them:

| Keys | What HDE does |
|---|---|
| Win+number, Win+T, Win+B | the docks |
| Win+P | `DisplaySwitch.exe` |
| Win+Shift+S | `ms-screenclip:` |
| Win+A, Win+N | quick settings, notifications |
| Win+Ctrl+D / F4 / arrows | HDE's desktops |
| Win+Up/Down/Left/Right | snapping with the radial menu's window actions, if Windows' own snapping is Explorer's (to check) |
| Win+V (clipboard history), Win+. (emoji), Win+H (voice typing) | the text-input host may answer them without Explorer (to check); if not, there's no supported way to open them |

### 8. Virtual desktops (L, documented calls, own design)
- **Why HDE's own:** Windows' virtual desktops live in Explorer, so without it there are none.
- **How:** desktops of HDE's own, as VirtuaWin and Dexpot did. Each window belongs to one
  desktop. Switching hides the other desktops' windows (`ShowWindow` without activating) and
  shows the new one's, keeping their order and focus.
- **The rest of HDE:** gardens and docks already follow pages; desktops become the same idea.
- **Checked (v0.34):** Explorer, not DWM, owns Windows' desktops: `twinui.pcshell.dll` is loaded
  by `explorer.exe` (and `sihost.exe`), the `ImmersiveShell` object has no registered server, and
  DWM only cloaks windows (`DWM_CLOAKED_SHELL`) when the shell asks. Done: HDE's desktops answer
  for Windows' in `VirtualDesktops` and `VirtualDesktopControl`, and a pin command.
- **Limits:**
  - windows run as administrator need the v0.33 helper;
  - some programs dislike being hidden (games, overlays): an exceptions list;
  - pinned windows show on all desktops.
- **Only as the shell:** beside Explorer, Windows' own desktops stay.
- **Done (v0.34):** `HdeDesktops.cs`, with Win+Ctrl+D, F4, Left/Right and Shift+Left/Right. Not yet:
  the exceptions list, gardens following them, a pin command.

### 9. AutoPlay and safely removing drives (M, documented)
- **AutoPlay:** HDE watches `WM_DEVICECHANGE` for new volumes and offers the AutoPlay handlers
  Windows lists for that kind of media, or opens the drive. Settings → AutoPlay's choices are
  respected.
- **Eject:** if `stobject` (item 3) doesn't load, a dock button lists removable drives and ejects
  with `CM_Request_Device_Eject`.
- **Done (v0.34):** `Drives.cs`: the pop-up offers *Open folder* and *Eject* (ejecting from the
  pop-up, not a dock button). Other programs' AutoPlay handlers aren't offered: they're COM
  handlers Explorer runs; HDE asks instead.

### 10. Wallpaper slideshow and Spotlight (S–M)
- **Without Explorer**, the desktop window still draws one wallpaper; Explorer runs the slideshow
  and Spotlight.
- **HDE** already draws a wallpaper per page, and can take turns through a folder. Spotlight's
  pictures are a documented feed (to check), so they can be shown as a slideshow source.
- **Done (v0.34):** Windows' own slideshow setting is followed (`WallpaperSlideshow.cs`). HDE's
  per-page wallpapers are one picture each, so "taking turns through a folder" above was wrong.
  Spotlight: one of the Spotlight pictures already on the PC each day (nothing downloaded).

### 11. Thumbnail toolbar buttons (done in v0.34: readable, see the inventory)
HDE already receives `ITaskbarList3` messages beside Explorer (progress and badges). The spike:
log what arrives when a program adds thumbnail buttons, which v0.22 thought unreadable. If the
data can be reached, previews get the buttons. If not, it stays a documented gap.

### 12. Pinned and frequent jump-list items (M, undocumented)
`AutomaticDestinations` files are OLE compound files with a `DestList` stream (documented by
forensics tools). Reading them gives the pins Explorer keeps. This is useful beside Explorer too.
- **Done (v0.34):** `JumpLists.Pinned.cs`; checked read-only on this PC (46 files, one app's 6 pins,
  all read). Pinning and unpinning from HDE is not done: it would mean writing Explorer's file.

### 13. Smaller things to check in the test account
- Touch keyboard (`TabTip`), pen menu, emoji panel.
- Windows' Settings and store apps starting (they shouldn't need Explorer).
- Windows' own Snap layouts flyout, which belongs to Explorer (HDE's radial menu has snapping;
  Win+arrows are HDE's since v0.34, or FancyZones' with its "Override Windows Snap" on).
- Widgets board (Win+W): Explorer's; HDE's widgets stand in.
- The Copilot key: starts its app.

## What still limits HDE as the shell, and the way past each (2026-12-19)

| Limit | Way past it | Effort, risk |
|---|---|---|
| **Nothing has been tried live without Explorer.** Everything below "done" is unit-tested and read-only checked | Windows Sandbox (a throwaway Windows, nothing of the account touched): HDE copied in, the `Shell` value set there, a checklist run by script with pictures of each step. Then a local test account | M; needs 2–3 GB of memory free |
| ~~An empty screen if HDE crashes~~ | **Done:** the guard (`ShellGuard.cs`) | – |
| ~~HDE restarting itself came back without its shell duties~~ | **Done:** the guard starts it again with `--shell` | – |
| Store apps and Windows' Settings may not open: their windows are placed by the immersive shell, which Explorer provides | First to check in the sandbox. If they don't: HDE opens the Control Panel's pages and its own panels for the settings, and says so for Store apps | Unknown until tried |
| Windows run as administrator stay on every one of HDE's desktops, and Win+arrows don't move them | The administrator helper already moves and shows such windows for groups: the same jobs asked for by `HdeDesktops` and `WindowSnap`, once the user lets it start | S–M, low |
| Shortcuts aren't seen while an administrator's program is in front | `uiAccess` with a signed HDE (v1.0). Until then: `RegisterHotKey` for those Windows allows, which does work there | S; the rest waits for signing |
| AutoPlay offers only *Open folder* and *Eject* | Windows lists the handlers in the registry (`AutoplayHandlers`); those with a command line can be started as they are, COM ones through `IHWEventHandler` | M, medium |
| Win+V, Win+. and Win+H may do nothing | To check in the sandbox: they belong to the text-input host, not to Explorer. If not: HDE's own clipboard list (text and pictures, in memory only) | S to check, M to make |
| No language indicator in the notification area | The switcher exists (`LanguageSwitcher.cs`): a dock button with the current language | S, low |
| Night light, airplane mode and energy saver open Settings | Airplane mode: the radios' public API (`Windows.Devices.Radios`), each radio. Night light and energy saver have no public way | S for the radios |
| Custom window previews and clips | Not read: programs give them to Explorer's process only. Live pictures stand in | Left as it is |
| Programs that look for Explorer itself (some shell extensions, cloud drives' state icons) | Cloud states can be read from the files' attributes (`FILE_ATTRIBUTE_PINNED`, `RECALL_ON_DATA_ACCESS`). Extensions that need Explorer's process: none | S for the states |

Order: the sandbox first (it decides what Store apps and the text-input keys need), then the
administrator's windows, the language button, AutoPlay.

## Not planned
- **Windows' own flyouts and panes** (Explorer's quick settings, notification center, Start,
  Search, widgets board): they can't be started without Explorer. HDE draws its own instead (above).
- **Windows' virtual desktops** without Explorer: HDE's own replace them (item 8).

## Order
1. Items 2, 7 and 1 first: small, documented, and what's missed every minute.
2. The item 3 and 11 spikes alongside.
3. Then 4 (notifications), 5 (quick settings) and 6 (Alt+Tab).
4. Then 8 (desktops).
5. Items 9, 10 and 12 when convenient.

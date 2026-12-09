# Spikes

Small experiments to find out early what Windows allows, before the modules that need it are built
(ROADMAP v0.20). Not part of `Huma.sln` and never shipped.

```powershell
dotnet run --project tools/spikes -- <spike> [options]
```

Every spike puts things back as they were when it ends (Enter in the console). Only `radial
--check` leaves the desktop alone; the others change it while they run, so save your work first.

| Spike | Question | For | Result |
|---|---|---|---|
| `radial --check` | Does a menu shown with `WS_EX_NOACTIVATE` leave the window in front in front? | v0.27 radial menu | **Yes** (2026-12-08, Windows 11): shown off screen, the window in front didn't change |
| `radial` | Clicking it: do the keys it sends (Ctrl+C, Ctrl+V…) reach the window underneath? | v0.27 | Not run yet: click into an editor, then the menu's buttons |
| `appbar [left\|top\|right\|bottom]` | Can a dock reserve an edge next to Windows' taskbar, so maximized windows stop at it? | v0.21 docks | Not run yet |
| `hide-taskbar` | Can Windows 11's taskbars be hidden cleanly (the space given back) and restored exactly? | v0.25 | Not run yet |
| `tray` | Can HUMA receive the notification area's icons while Explorer's taskbar runs (passing them on), and without it? | v0.23 notification area | Not run yet |

## What each does

- **radial**: a small topmost tool window with `WS_EX_NOACTIVATE`; it also answers
  `WM_MOUSEACTIVATE` with "don't activate". Its buttons press keys with `HumaActions` (the core's
  action model), so they land in whatever window is in front.
- **appbar**: registers an app bar with `SHAppBarMessage` (`ABM_NEW`, `ABM_QUERYPOS`, `ABM_SETPOS`)
  48 pixels thick on an edge of the main screen, and removes it (`ABM_REMOVE`) on Enter.
- **hide-taskbar**: turns the taskbar's auto-hide on (so the work area reaches the screen edge),
  hides `Shell_TrayWnd` and every `Shell_SecondaryTrayWnd`, and on Enter shows them again with
  auto-hide as it was. Watch whether the taskbar comes back by itself (Win key, notifications,
  Explorer restarting).
- **tray**: creates a second window of class `Shell_TrayWnd`, topmost so `Shell_NotifyIcon` finds it
  first, and broadcasts `TaskbarCreated` so programs add their icons again. Each message is printed
  (add, modify, delete; program, id, tooltip) and passed on to Explorer's taskbar, so it keeps
  working; app bar and icon-position requests that come the same way are passed on too. To try it
  without Explorer, run it inside the test mode (`tools/without-explorer.ps1`). Watch whether
  Explorer takes the top place back, and which programs don't re-add their icons on request.

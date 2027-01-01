# System Monitor

![Windows 10/11](https://img.shields.io/badge/Windows-10%2F11-0078D6?logo=windows&logoColor=white)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white)
![License: MIT](https://img.shields.io/badge/license-MIT-green)

An always-on-top HUD for PC gaming. Shows CPU, GPU, RAM, temperatures and FPS over your game, and lives in the system tray.

## What you see

![Overlay preview](Assets/overlay-mockup.png)

- **FPS**: current, 10 s average, 60 s 1% low, 0.1% low, and frame time (ms)
- **CPU / GPU / RAM**: usage, temperatures, clocks, VRAM, GPU power (W), fan RPM, per-device bars
- **Graph**: recent frame-time history
- **Placement**: 9 preset positions, or drag a free **Custom** position

See [docs/overlay-metrics.md](docs/overlay-metrics.md) for the full survey of overlay metrics: what is shown, where it comes from, and what is deliberately left out.

## Features

- Always-on-top, adjustable opacity, monochrome dark UI
- Tray based: double-click for Settings, right-click for the menu
- Multi-monitor: choose where the HUD sits and which display's game is measured
- Hotkeys to show/hide, switch monitor and cycle position
- Click any part of the live preview to change its colour and opacity
- Start with Windows; single instance (launching again opens Settings)
- Changes apply immediately, with no Save button
- **Clean up** menu: has three cards, **RAM**, **STORAGE** and **SYSTEM TRAY**, each with a **Clean** button that opens its review window. **RAM** lists System Monitor's own .NET garbage collection plus top-level processes using 100 MB or more of RAM or holding dedicated VRAM, with both values shown as `448 MB (53 MB VRAM)`. Child/background helper processes of another running non-shell app (e.g. a firefox process started by firefox) are omitted because closing the parent ends them. Each process description shows only its program purpose and publisher; a **VRAM only** filter narrows the list to items holding VRAM, and a **Path** button opens File Explorer with the program's executable selected. Ticking items and pressing **OK** ends those processes like Task Manager's **End task**, freeing both RAM and VRAM. **Storage** lists temp entries, downloads, broken shortcuts, empty folders and leftover app data that are not in use. System processes, installed programs and items in use by a process are never listed
- On first open the window is sized to fit all three cards, or just **LIVE MONITORING** when the screen is too short

## Hotkeys

| Action | Default |
|--------|---------|
| Show / hide overlay | `Ctrl + Shift + 1` |
| Switch overlay display | `Ctrl + Shift + 2` |
| Cycle position | `Ctrl + Shift + 3` |
| Move a Custom overlay | `Ctrl + Shift` + drag |

To change one: open Settings, click the shortcut box, press the keys. Every hotkey needs at least one modifier (`Ctrl`, `Alt`, `Shift`, `Win`). Invalid or duplicate bindings are repaired on load. If a saved hotkey is already in use when the app starts, the default shortcut is used for that session only (and reported in Settings) without overwriting the saved binding on disk; if that default fallback shortcut is also already in use, no shortcut is registered and a notice is shown.

## Settings

Open Settings from the tray icon. Changes apply immediately and are written automatically to `SystemMonitor.json` next to the executable (the runtime folder), so settings travel with a copy of the .exe. Slider and colour bursts are debounced (~0.6 s) into one write, while hotkey changes are saved immediately. The indicator at the bottom right shows `Saving changes…`, `✓ Changes are saved automatically.`, or `✕ Changes are not saved`; a failed write shows the error reason in the warning banner, which stays visible when reopening Settings until a save succeeds.

When the app starts and no `SystemMonitor.json` exists yet next to the executable, an existing `%LOCALAPPDATA%\SystemMonitor\settings.json` or `%APPDATA%\SystemMonitor\settings.json` is moved there. Everything the app creates for itself lives in that same runtime folder — settings, their `.bak` backups and `.tmp` writes, and the cleanup tracker's `cleanup-idle.json` — and the app writes no log files elsewhere. (Clean up still scans the user folders it exists to clean.) At startup, an unparseable file is backed up to `SystemMonitor.json.corrupt-<timestamp>.bak` and a notice is shown; an unreadable or locked file is left untouched and never overwritten at startup, and defaults are never auto-saved over a failed load.

- **General**: overlay on start, start minimized, start with Windows, close-to-tray, refresh interval slider (0.2 to 2 s in 0.1 s steps)
- **Overlay**: display, data source, position, opacity
- **Customize**: click the preview, pick a colour chip or swatch, adjust opacity. Items whose sensor is not supported on this PC, and second-GPU items on single-GPU systems, are hidden from the list and preview. GPU rows are numbered (GPU 1 / GPU 2) only when items from more than one GPU are shown.
- **About**: version and developer, and an Install / Uninstall PawnIO button that runs `winget` after a Cancel/OK confirmation and becomes Uninstall once PawnIO is installed

**LIVE MONITORING** only shows rows that have a value: frame time, 0.1% low, GPU power and every other row without a reading are hidden rather than shown as dashes or N/A. Related readings share a row (at most three values; e.g. CPU usage, temperature and clock, or GPU usage, temperature and clock), with frame time directly below FPS and each fan on its own row. Overlay items backed by a supported sensor keep their row (blank until the first reading) so the overlay does not resize as values arrive, while sensors the PC does not have stay omitted. If CPU temperature or clock is unavailable, or the PawnIO driver is missing or outdated, a notice under the live readings explains what to do. Permanently unavailable values (such as an integrated GPU's fan) are omitted from both live monitoring and overlay-item selection.

Close or the window's X exits the app, unless **Minimize to notification area when closing** is enabled.

## Clean up

The **Clean up** panel has three cards, **RAM**, **STORAGE** and **SYSTEM TRAY**. Each card has a **Clean** button that opens its review window.

- **RAM**: lists System Monitor's own .NET garbage collection plus top-level processes using 100 MB or more of RAM or holding dedicated VRAM, each with its PID. Child/background helper processes of another running non-shell app (e.g. a firefox process started by firefox) are omitted because closing the parent ends them. A process holding VRAM shows both values, e.g. `448 MB (53 MB VRAM)`; ones without VRAM show only RAM. The **VRAM only** push-down toggle on the right filters to items holding VRAM (pushed down = enabled, raised = disabled). Each process entry has a **Path** button below its RAM/VRAM usage that opens File Explorer with the program's executable selected; it is hidden when the executable path is unknown and disabled if the file no longer exists. Ticking one and pressing **OK** ends the process, freeing both RAM and VRAM (the same kill as Task Manager's **End task**)
- **Storage**: lists temp entries in `%TEMP%` unchanged for 1 day and unused, files in Downloads unchanged for 1 month and unused (in-progress partial downloads excluded), `.lnk` shortcuts whose target no longer exists (only the `.lnk` itself is deleted), empty folders older than 1 month under the main user folders, and `%APPDATA%` / `%LOCALAPPDATA%` folders unchanged for 1 month and unused and not matching any installed or running program. Items in use by a process (open files or folders) are never listed; system folders, Program Files and links/junctions are never touched, and deleting an empty folder also removes parent folders that become empty up to the user folders
- **SYSTEM TRAY**: lists duplicate notification area icon entries Windows keeps under `HKCU\Control Panel\NotifyIconSettings\` (keeping the newest entry per app), entries not yet shown directly on the taskbar, and restores the hidden icons arrow (`TrayNotify\SystemTrayChevronVisibility` = 1) and the legacy always-show-all-icons setting (`Explorer\EnableAutoTray` = 0). Registry writes are HKCU only, need no elevation, and no running program is closed.

When closing a process, System Monitor verifies the process start time; closing a VRAM-holding process frees both its RAM and VRAM. After a cleanup the list is scanned again so only items that still exist remain.

Every item shows its name, publisher and a short description in that order, plus its size when it frees space; nothing is checked by default. Each process description shows the program purpose (known apps like Firefox or Visual Studio by purpose; unknown ones use their file description, or an estimated purpose based on the process name when the file has no useful description) and its publisher is shown on its own line. **Check all** / **Uncheck all** toggles the whole list, or only the visible items while **VRAM only** is pushed down, **Cancel** closes without changing anything, and **OK** acts only on the ticked items and reports how much was freed and how many items could not be removed. Closing apps can lose unsaved work.

## Requirements and limits

- Windows 10/11. The .NET 10 SDK is only needed to build; the Release .exe needs no runtime
- Version 1.3
- Administrator rights for CPU temperatures and ETW FPS capture
- CPU temperature and low-level motherboard sensors need the PawnIO kernel driver used by LibreHardwareMonitor 0.9.6. Install it from https://pawnio.eu, with `winget install namazso.PawnIO`, or from the **About** tab (with confirmation), which can also remove it, then restart System Monitor. Without it, CPU temperature is omitted and the live notice explains how to install it; GPU vendor-API readings still work
- CPU clock falls back to Windows power information when the hardware sensor is unavailable
- Integrated GPUs expose no fan sensor, so their fan entry is omitted completely
- Exclusive-fullscreen games may cover the overlay. Use borderless or windowed mode
- The tray icon may sit in the "Show hidden icons" overflow

## License

MIT

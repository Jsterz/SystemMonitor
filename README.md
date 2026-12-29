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
- **Clean up** menu: scan for unused RAM that can be released without closing apps, stale VRAM held by idle processes (such as local AI models left loaded), or storage clutter (temp files, old downloads, broken shortcuts, empty folders, leftover app data), review the list and tick what to act on. Process cleanup is strict: a process with a window on screen, active audio, or in the same process tree as either is never listed, and a process must be at least 10 minutes old and observed idle before it appears
- On first open the window is sized to fit both cards, or just **LIVE MONITORING** when the screen is too short

## Hotkeys

| Action | Default |
|--------|---------|
| Show / hide overlay | `Ctrl + Shift + 1` |
| Switch overlay display | `Ctrl + Shift + 2` |
| Cycle position | `Ctrl + Shift + 3` |
| Move a Custom overlay | `Ctrl + Shift` + drag |

To change one: open Settings, click the shortcut box, press the keys. Every hotkey needs at least one modifier (`Ctrl`, `Alt`, `Shift`, `Win`). Invalid or duplicate bindings are repaired on load.

## Settings

Open Settings from the tray icon. Changes are saved as you make them.

- **General**: overlay on start, start minimized, start with Windows, close-to-tray, refresh interval slider (0.2 to 2 s in 0.1 s steps)
- **Overlay**: display, data source, position, opacity
- **Customize**: click the preview, pick a colour chip or swatch, adjust opacity. Items whose sensor is not supported on this PC, and second-GPU items on single-GPU systems, are hidden from the list and preview. GPU rows are numbered (GPU 1 / GPU 2) only when items from more than one GPU are shown.
- **About**: version and developer, and an Install / Uninstall PawnIO button that runs `winget` after a Cancel/OK confirmation and becomes Uninstall once PawnIO is installed

**LIVE MONITORING** only shows rows that have a value: frame time, 0.1% low, GPU power and every other row without a reading are hidden rather than shown as dashes or N/A. Related readings share a row (at most three values; e.g. CPU usage, temperature and clock, or GPU usage, temperature and clock), with frame time directly below FPS and each fan on its own row. Overlay items backed by a supported sensor keep their row (blank until the first reading) so the overlay does not resize as values arrive, while sensors the PC does not have stay omitted. If CPU temperature or clock is unavailable, or the PawnIO driver is missing or outdated, a notice under the live readings explains what to do. Permanently unavailable values (such as an integrated GPU's fan) are omitted from both live monitoring and overlay-item selection.

Close or the window's X exits the app, unless **Minimize to notification area when closing** is enabled.

## Clean up

The **Clean up** menu has three cards, **RAM**, **VRAM** and **Storage**, each with a **Scan & clean up** button that opens its own window and starts scanning immediately.

- **RAM**: lists System Monitor's own .NET garbage and running processes using 100 MB or more whose unused memory can be moved out of RAM without closing them; no app or window is ever closed from the RAM list
- **VRAM**: lists processes holding 512 MB or more of dedicated video memory that pass the idle process criteria below, such as ComfyUI or llama.cpp with a model left loaded; ticking one and pressing **OK** closes the process so the VRAM is freed for other apps, and windowed processes are closed gracefully
- **Storage**: lists temp files and folders in `%TEMP%` whose whole tree is unchanged for 24 hours and unused, files in Downloads not changed for 90 days and unused (in-progress downloads excluded), `.lnk` shortcuts on the Desktop and Start Menu whose target no longer exists (only the `.lnk` itself is deleted), empty folders older than 30 days under the main user folders, and `%APPDATA%` / `%LOCALAPPDATA%` folders whose whole tree is unchanged for 180 days, unused and not matching any installed or running program. Files or folders that are in use or changed since the scan are never listed or deleted. System folders, Program Files and links/junctions are never touched

Processes are only listed for cleanup when all of these hold:

- no window on screen: a process with a visible, non-minimized window is never listed, and neither is any process in the same process tree (parent, child or sibling) as one
- no active audio session, and not in the same process tree as a process with one
- at least 10 minutes old
- under 1% CPU and GPU activity and at most 1 KB of I/O in the sample; for VRAM, missing GPU activity is never listed and the sample is 1 second
- observed idle long enough: 10 minutes for a windowless process, 15 minutes for one with only minimized or hidden windows

Windows has no reliable per-process last-accessed timestamp, so System Monitor tracks each process's last activity itself from CPU and I/O deltas, foreground and on-screen windows, and active audio, saved in `%LOCALAPPDATA%\SystemMonitor\cleanup-idle.json`. Idle time is only counted while System Monitor actually observed the process: a newly seen process starts from zero; a process seen before a gap in monitoring resumes from its previously observed idle time (the gap itself is never counted), never from its start time, and nothing is listed until the full idle period has been observed. When closing, System Monitor verifies the process start time and never kills child processes.

Every item shows its name and a short description, plus its size when it frees space; nothing is checked by default. **Check all** / **Uncheck all** toggles the whole list, **Cancel** closes without changing anything, and **OK** acts only on the ticked items and reports how much was freed and how many items could not be removed. Closing apps can lose unsaved work.

## Requirements and limits

- Windows 10/11. The .NET 10 SDK is only needed to build; the Release .exe needs no runtime
- Version 1.2
- Administrator rights for CPU temperatures and ETW FPS capture
- CPU temperature and low-level motherboard sensors need the PawnIO kernel driver used by LibreHardwareMonitor 0.9.6. Install it from https://pawnio.eu, with `winget install namazso.PawnIO`, or from the **About** tab (with confirmation), which can also remove it, then restart System Monitor. Without it, CPU temperature is omitted and the live notice explains how to install it; GPU vendor-API readings still work
- CPU clock falls back to Windows power information when the hardware sensor is unavailable
- Integrated GPUs expose no fan sensor, so their fan entry is omitted completely
- Exclusive-fullscreen games may cover the overlay. Use borderless or windowed mode
- The tray icon may sit in the "Show hidden icons" overflow

## License

MIT

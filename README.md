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

## Requirements and limits

- Windows 10/11. The .NET 10 SDK is only needed to build; the Release .exe needs no runtime
- Version 1.1
- Administrator rights for CPU temperatures and ETW FPS capture
- CPU temperature and low-level motherboard sensors need the PawnIO kernel driver used by LibreHardwareMonitor 0.9.6. Install it from https://pawnio.eu, with `winget install namazso.PawnIO`, or from the **About** tab (with confirmation), which can also remove it, then restart System Monitor. Without it, CPU temperature is omitted and the live notice explains how to install it; GPU vendor-API readings still work
- CPU clock falls back to Windows power information when the hardware sensor is unavailable
- Integrated GPUs expose no fan sensor, so their fan entry is omitted completely
- Exclusive-fullscreen games may cover the overlay. Use borderless or windowed mode
- The tray icon may sit in the "Show hidden icons" overflow

## License

MIT

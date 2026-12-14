<p align="center">
  <img src="Assets/gamer-monitor-icon.svg" alt="System Monitor" width="110" />
</p>

# System Monitor

![Windows 10/11](https://img.shields.io/badge/Windows-10%2F11-0078D6?logo=windows&logoColor=white)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white)
![License: MIT](https://img.shields.io/badge/license-MIT-green)

An always-on-top HUD for PC gaming. Shows CPU, GPU, RAM, temperatures and FPS over your game, and lives in the system tray.

## Quick start

1. `dotnet build -c Release`
2. Run `bin\Release\SystemMonitor.exe` — it is self-contained, so copy it anywhere.
3. Right-click the tray icon → **Open SystemMonitor** to change settings.

> Close the app before a Release rebuild. Windows locks the .exe while it is open.

## What you see

```text
┌───────────────────────────────┐
│ CPU  42%  ████░░░░  58°C      │
│ GPU  97%  ███████░  71°C      │
│ RAM  12.4 / 32 GB             │
│ ▁▂▃▅▇▅▃▂▁▄▆█▅▂▁  frame graph │
│ 144 FPS   avg 139   1% 121    │
└───────────────────────────────┘
```

- **FPS** — current, ~10 s average, ~60 s 1% low
- **CPU / GPU / RAM** — usage, temperatures, per-device bars
- **Graph** — recent frame-time history
- **Placement** — 9 preset positions, or drag a free **Custom** position

## Features

- Always-on-top, adjustable opacity, monochrome dark UI
- Tray based: double-click for Settings, right-click for the menu
- Multi-monitor — choose where the HUD sits and which display's game is measured
- Hotkeys to show/hide, switch monitor and cycle position
- Click any part of the live preview to change its colour and opacity
- Start with Windows; single instance (launching again opens Settings)
- Changes apply immediately — no Save button

## Hotkeys

| Action | Default |
|--------|---------|
| Show / hide overlay | `Ctrl + Shift + 1` |
| Switch overlay display | `Ctrl + Shift + 2` |
| Cycle position | `Ctrl + Shift + 3` |
| Move a Custom overlay | `Ctrl + Shift` + drag |

To change one: open Settings, click the shortcut box, press the keys. Every hotkey needs at least one modifier (`Ctrl`, `Alt`, `Shift`, `Win`); invalid or duplicate bindings are repaired on load.

## Settings

Open Settings from the tray icon. Changes are saved as you make them.

- **General** — overlay on start, start minimized, start with Windows, close-to-tray, refresh interval (0.5–5 s)
- **Overlay** — display, data source, position, opacity
- **Customize** — click the preview, pick a colour chip or swatch, adjust opacity

Close or the window's X exits the app, unless **Minimize to notification area when closing** is enabled.

## Settings file

`SystemMonitor.json` lives next to the .exe. Copy the .exe and .json together to move your setup.

- Main fields: `MonitorDeviceName`, `OverlayCorner`, `OverlayOpacity`, `UpdateIntervalMs`, `HotkeyModifiers` / `HotkeyVirtualKey`, `Colors`
- Full list: [Models/AppSettings.cs](Models/AppSettings.cs)
- A corrupt file is preserved as `SystemMonitor.json.corrupt-<timestamp>.bak` and the app starts with defaults

## GitHub scripts

Two double-click scripts in the repo root. Git for Windows is the only requirement.

- `github-backup.bat ["message"]` — commits everything not ignored (see `.gitignore`) and pushes `main`
- `github-checkout.bat [branch] [url]` — fetches and fast-forward pulls, or checks the repo out into an empty folder

The repository URL is set in both scripts. Over HTTPS, Git Credential Manager handles the GitHub sign-in.

## Requirements and limits

- Windows 10/11; .NET 10 SDK only to build (Release .exe needs no runtime)
- Administrator rights for CPU temperatures and ETW FPS capture
- Exclusive-fullscreen games may cover the overlay — use borderless or windowed mode
- The tray icon may sit in the "Show hidden icons" overflow

## License

MIT

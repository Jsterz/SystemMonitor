# System Monitor

A gaming system monitor with an always-on-top overlay, system tray integration, and configurable hotkeys.

## Features

- **Always-on-top overlay** showing CPU/GPU usage, temperatures, RAM, and FPS (current, average, 1% low)
- **Minimizes to system tray** with context menu (Open SystemMonitor / Hide overlay / Exit)
- **Customizable hotkey** to toggle overlay visibility (default: `Ctrl + Shift + 1`)
- **Multi-monitor support** — choose which display the overlay appears on
- **Independent data source** — keep the HUD on one display while measuring a game running on another
- **Configurable overlay position** — all four corners, edge centres and the
  screen centre, or a free **Custom** position you drag with `Ctrl + Shift`
- **Configurable overlay opacity**
- **Customizable overlay colours** — edit every overlay colour from a clickable
  preview in the settings window (background, border, labels, values, FPS accent,
  per-device bars, graph, temperature colours)
- **Start with Windows** — an elevated Task Scheduler task when admin rights are
  available, otherwise a per-user Run-key entry (requires admin at sign-in for
  silent elevation)
- **Single-instance enforcement** — launching again opens the settings window
- **Live settings** — display, corner, opacity, update interval, hotkey and startup changes apply immediately
- **Monochrome dark UI** built from black, white and gray tones

## Requirements

- Windows 10/11
- .NET 10 SDK to build; the Release executable is self-contained and needs no runtime
- **Administrator rights required** for:
  - CPU temperature monitoring (via LibreHardwareMonitor)
  - FPS capture via ETW (DXGI/D3D9 present events)
- UAC `ConsentPromptBehaviorAdmin=0` recommended for silent elevation

## Building

```powershell
dotnet build -c Release
```

Building Release produces a self-contained single-file executable at
`bin\Release\SystemMonitor.exe`. Run that file directly; the build does not
start it automatically. The same happens when building the Release
configuration from Visual Studio.

.NET only creates single-file applications through its bundling pipeline, so
the project runs that step automatically as part of the Release build. There
is no separate **Publish** command to invoke.

The normal build output stays in `bin\Release\net10.0-windows\` for Visual
Studio, while `bin\Release\SystemMonitor.exe` is the self-contained file you
can copy anywhere and run. Close the running app before rebuilding Release,
because Windows locks the executable while it is open.

Debug builds stay in `bin\Debug\net10.0-windows\` and are not bundled.

To remove build output while keeping the `bin\Debug` and `bin\Release`
folders themselves:

```powershell
dotnet clean
```

To bundle manually (for example for a different runtime):

```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

## GitHub checkout & backup scripts

Two double-click batch scripts in the repo root (only Git for Windows is required; `gh` is not needed):
- `github-backup.bat ["commit message"]` — stages everything not ignored (see `.gitignore`), commits (a timestamped message is used when none is given), writes a local git bundle to `..\Backups\<folder>\backup-<timestamp>.bundle`, and pushes the current branch to `origin`. On first run, when there is no `.git` yet, it initialises the repo and asks for the GitHub URL.
- `github-checkout.bat [branch] [repo-url]` — in an existing repo it fetches, switches branch and fast-forward pulls (it refuses to run with uncommitted changes, so back up first); in an empty folder it checks the repo out into that folder; in a folder of files without `.git` it initialises git and checks out after asking, since tracked files will be overwritten.

Before first use, set the real values on the `REPO_URL` line at the top of each script, or pass them as arguments / environment variables (`GITHUB_REPO_URL`, `GITHUB_BRANCH`; set `GITHUB_BACKUP_BUNDLE=0` to skip the local bundle). Over HTTPS, Git's Credential Manager sign-in prompt handles the GitHub login.

## Settings window

Double-click the tray icon to show or hide Settings (launch System Monitor again to bring it up); right-click the tray icon for its menu. There is no Save or Cancel button — every change (display, data source, corner, opacity, colours, hotkey, startup options) is applied and persisted immediately. **Close** and the window's X exit System Monitor, unless **Minimize to the notification area when closing** is enabled in the General card; then the window is hidden and the overlay and tray icon keep running.

### Customize

The **Customize** card shows a live mock-up of the overlay. Click a part of the
preview (header, FPS number, graph, the CPU/GPU/RAM rows, the values or the
empty background) or pick one of the grouped colour chips below it, then choose
a colour from the swatches or the rainbow **Custom** swatch (which opens the
colour picker). The **Editing** panel adjusts that colour's opacity, and
**Reset this colour** restores it to its default. Colours are stored in
the settings file and applied to the overlay straight away.

The Overlay section has two display choices:

- **Overlay display** — the monitor where the HUD is drawn.
- **Data source** — the monitor whose game/application is measured for FPS.
  Leave it on **Automatic (active game)** to follow the foreground game, or
  pick a monitor to measure a game running there while the HUD stays on a
  different monitor.

**Position** lists every corner, the edge centres, the screen centre and
**Custom**. Choose **Custom** and then hold `Ctrl + Shift`, click the overlay
and drag it anywhere on the display. The menu entry updates to show the offset
from the display's top-left, e.g. `Custom (200, 200)`, and that position is
saved.

## Configuration

Settings are stored in `SystemMonitor.json` in the same directory as the
executable that was launched (e.g. next to `bin\Release\SystemMonitor.exe`),
so copying the .exe and .json together moves the whole setup. An existing
`%LOCALAPPDATA%\SystemMonitor\settings.json` (or the older
`%APPDATA%\SystemMonitor\settings.json`) is moved there automatically on
first launch. The app reads and writes no other files, with one exception:
an unparseable settings file (truncated write, stray edit) is preserved as
`SystemMonitor.json.corrupt-<timestamp>.bak` — a later corrupt file never
overwrites an earlier backup — and the app starts with defaults.
Unrecognized enum values, such as an unknown `OverlayCorner` name, fall
back to their defaults while every other setting is kept.

| Setting | Description |
|---------|-------------|
| `MonitorDeviceName` | Display that hosts the overlay (e.g. `\\.\DISPLAY5`) |
| `DataMonitorDeviceName` | Display whose game data is measured; empty = automatic |
| `OverlayCorner` | `TopLeft`, `TopCenter`, `TopRight`, `MiddleLeft`, `Center`, `MiddleRight`, `BottomLeft`, `BottomCenter`, `BottomRight`, `Custom` |
| `OverlayCustomX` / `OverlayCustomY` | Custom overlay offset in pixels from the display's top-left (used when `OverlayCorner` is `Custom`; may legitimately be negative when the display sits left of/above the primary) |
| `OverlayCustomPositionSet` | True once a custom position has been chosen; X/Y are meaningful only when this is true |
| `OverlayOpacity` | 0.0–1.0 |
| `ShowOverlayOnStart` | Show overlay automatically on launch |
| `StartWithWindows` | Startup entry (scheduled task or Run key) |
| `StartMinimized` | Launch minimized to tray |
| `MinimizeOnClose` | Close the settings window to the tray instead of exiting (default: false) |
| `UpdateIntervalMs` | How often CPU, GPU, RAM and FPS readings refresh, in milliseconds (default: 1000, clamped to 500–5000). The General card offers presets of 0.5 s / 1 s / 2 s / 3 s / 5 s; a valid non-preset value from a hand-edited file still displays (e.g. `1.5 s` for 1500) |
| `HotkeyModifiers` / `HotkeyVirtualKey` | Toggle hotkey (Win32 virtual key codes) |
| `MonitorHotkeyModifiers` / `MonitorHotkeyVirtualKey` | Switch-monitor hotkey |
| `PositionHotkeyModifiers` / `PositionHotkeyVirtualKey` | Switch-position hotkey |
| `Colors` | Overlay colour palette (`Background`, `Border`, `Heading`, `Text`, `Accent`, `CpuBar`, `GpuBar`, `RamBar`, `Graph`, `Warm`, `Hot`) |

## Hotkey Format

The hotkey **must include at least one modifier** (`Ctrl`, `Alt`, `Shift`, `Win`).
Default: `Ctrl + Shift + 1` (modifiers=6, vk=49). The monitor-switch hotkey defaults to `Ctrl + Shift + 2` (modifiers=6, vk=50). The position-switch hotkey defaults to `Ctrl + Shift + 3` (modifiers=6, vk=51); pressing it moves the overlay to the next preset position in the **Position** list (Top left → Top center → … → Bottom right → Top left), skipping **Custom**.

Invalid stored combinations — no modifier, unknown modifier bits, or the same
combination bound to two actions — are automatically repaired to free
default bindings when settings load.

To change: open Settings, click the shortcut box, and press your desired combination.

## FPS Capture

Uses ETW to capture DXGI (`{CA11C036-0102-4A2D-A6AD-F03CFED5D3C9}`) and D3D9 (`{783ACA0A-790E-4D7F-8451-AA850511C6B9}`) present events.
- **Current FPS**: ~1 second window
- **Average FPS**: ~10 second window
- **1% Low FPS**: ~60 second window (sorted frame times, 1st percentile)

Targets the foreground process if it's presenting; otherwise uses the most recent presenting PID.

## Known Limitations

- **Exclusive fullscreen** games may cover the overlay. Use borderless/windowed mode for reliable overlay visibility.
- CPU temperature may be unavailable on some platforms without elevation.
- The tray icon lives in the "Show hidden icons" overflow area by default.

## License

MIT
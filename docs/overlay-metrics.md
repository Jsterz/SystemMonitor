# Overlay metrics survey

A survey of metrics commonly shown by gaming overlays, where System Monitor
gets them from, and whether they are shown. LIVE MONITORING rows without a
value are hidden rather than shown as `--` or `N/A`, while the overlay keeps
the row of any supported item so its layout stays fixed as values load;
unavailable sensors are omitted.

| Metric | Source | Status | Reason |
|--------|--------|--------|--------|
| Current FPS | ETW present events for the target process | Already present | Core overlay reading. |
| Average FPS | Rolling average of the same ETW present events | Already present | Shown alongside current FPS. |
| 1% low FPS | Rolling window of the same ETW present events | Already present | Shown alongside current FPS. |
| FPS graph | Recent frame-time history from the same ETW present events | Already present | Visualises frame pacing. |
| CPU usage | Windows performance counters | Already present | Core overlay reading. |
| GPU usage | GPU vendor APIs / LibreHardwareMonitor | Already present | Core overlay reading. |
| CPU / GPU temperatures | LibreHardwareMonitor (CPU needs PawnIO) and GPU vendor APIs | Already present | Core overlay reading; unavailable sensors are hidden. |
| CPU / GPU clocks | LibreHardwareMonitor, with a Windows power-information fallback for CPU clock | Already present | Core overlay reading. |
| VRAM usage | GPU vendor APIs / LibreHardwareMonitor | Already present | Core overlay reading. |
| RAM usage | Windows memory status | Already present | Core overlay reading. |
| Fan RPM | LibreHardwareMonitor / GPU vendor APIs | Already present | Integrated GPUs expose no fan sensor, so the row is omitted. |
| GPU numbering and target process | GPU enumeration and the ETW target process | Already present | Distinguishes GPU 1 / GPU 2 and names the measured game. |
| 0.1% low FPS | Rolling window of the same ETW present events | Added by this plan | Stricter tail metric than 1% low; same data source, no extra capture cost. |
| Frame time (ms) | Reciprocal of the same ETW present events | Added by this plan | Shows pacing directly; derived from data already captured. |
| GPU power (W) | GPU vendor APIs / LibreHardwareMonitor | Added by this plan | Available on most discrete GPUs; hidden when the sensor is absent. |
| Render latency / PC latency | Not available | Not added now | No supported user-mode source in the current ETW present events. |
| Rendered vs frame-generated FPS | Not available | Not added now | Present events do not identify generated frames. |
| Per-core / busiest-core CPU usage | Windows performance counters | Not added now | Needs per-core Windows counter work. |
| CPU power (W) | LibreHardwareMonitor | Not added now | LHM CPU power needs PawnIO and is hardware-specific. |
| GPU hotspot temperature | GPU vendor APIs | Not added now | Vendor-specific; core temperature remains the portable default. |
| API / resolution / refresh rate | Game / display configuration | Not added now | Static identity, not live performance telemetry. |

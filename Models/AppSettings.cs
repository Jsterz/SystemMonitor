using SystemMonitor.Interop;
using SystemMonitor.Services;

namespace SystemMonitor.Models;

public enum OverlayCorner
{
  TopLeft,
  TopCenter,
  TopRight,
  MiddleLeft,
  Center,
  MiddleRight,
  BottomLeft,
  BottomCenter,
  BottomRight,
  Custom
}

public static class HotkeyDefaults
{
  // Ctrl + Shift + 1
  public const uint Modifiers = 0x0006;
  public const uint VirtualKey = 0x31;

  // Ctrl + Shift + 2
  public const uint MonitorSwitchModifiers = 0x0006;
  public const uint MonitorSwitchVirtualKey = 0x32;

  // Ctrl + Shift + 3
  public const uint PositionSwitchModifiers = 0x0006;
  public const uint PositionSwitchVirtualKey = 0x33;
}

public sealed class AppSettings
{
  public const int MinUpdateIntervalMs = 200;
  public const int MaxUpdateIntervalMs = 2000;
  public const int UpdateIntervalStepMs = 100;

  /// <summary>Display that hosts the overlay window.</summary>
  public string MonitorDeviceName { get; set; } = string.Empty;

  /// <summary>
  /// Display whose game/application data is measured. Empty means automatic
  /// (follow the foreground or most recently presenting process).
  /// </summary>
  public string DataMonitorDeviceName { get; set; } = string.Empty;

  public OverlayCorner OverlayCorner { get; set; } = OverlayCorner.TopLeft;

  /// <summary>
  /// Top-left of the overlay in pixels relative to the host display's top-left.
  /// Only used when <see cref="OverlayCorner"/> is <see cref="OverlayCorner.Custom"/>.
  /// Meaningful only when <see cref="OverlayCustomPositionSet"/> is true; the
  /// coordinates may hold any sign (a monitor placed left of/above the primary).
  /// </summary>
  public int OverlayCustomX { get; set; } = -1;

  /// <summary>See <see cref="OverlayCustomX"/>.</summary>
  public int OverlayCustomY { get; set; } = -1;

  /// <summary>
  /// True once the user has dragged/picked a custom position; X/Y may then
  /// hold any sign. False means the custom position has not been set yet.
  /// </summary>
  public bool OverlayCustomPositionSet { get; set; }

  public double OverlayOpacity { get; set; } = 1.0;

  /// <summary>
  /// User scaling multiplier for the overlay, in percent of the automatic
  /// resolution-scaled size (100 = default, 200 = twice the automatic size).
  /// </summary>
  public int OverlayScalePercent { get; set; } = 100;

  /// <summary>Thickness of the overlay window border, in pixels (1-8).</summary>
  public int OverlayBorderThickness { get; set; } = 1;

  /// <summary>
  /// When true, the overlay hides while the mouse hovers it so the content
  /// behind it stays visible and clickable.
  /// </summary>
  public bool HideOverlayOnHover { get; set; } = true;

  /// <summary>
  /// Time in milliseconds a hovered overlay takes to fade away to fully
  /// transparent. 0 means it hides immediately.
  /// </summary>
  public int HideOverlayFadeAwayMs { get; set; }

  /// <summary>
  /// Time in milliseconds a hover-hidden overlay takes to fade back to full
  /// opacity after the mouse leaves it. 0 means it reappears immediately.
  /// </summary>
  public int HideOverlayReappearDelayMs { get; set; }

  /// <summary>
  /// Polling interval for the CPU/GPU/RAM/FPS sample updates, in
  /// milliseconds. Clamped to 200-2000 on normalize and snapped to 100 ms (0.1 s) steps.
  /// </summary>
  public int UpdateIntervalMs { get; set; } = 1000;

  public OverlayColors Colors { get; set; } = new();

  /// <summary>
  /// Per-item visibility, font family, size and text style for the overlay.
  /// Keyed by <see cref="OverlayItemDefinition.Id"/>.
  /// </summary>
  public Dictionary<string, OverlayItemSettings> OverlayItems { get; set; } =
      OverlayItemCatalog.CreateDefaults();

  /// <summary>
  /// Display order of overlay items (catalogue ids). Drives both the live
  /// overlay and the Customize preview. Missing/unknown ids are repaired on
  /// normalize.
  /// </summary>
  public List<string> OverlayItemOrder { get; set; } =
      OverlayItemCatalog.Definitions.Select(d => d.Id).ToList();

  public bool ShowOverlayOnStart { get; set; } = true;

  public bool StartWithWindows { get; set; }

  public bool StartMinimized { get; set; }

  /// <summary>
  /// When true, closing the settings window hides it to the notification area
  /// instead of exiting System Monitor.
  /// </summary>
  public bool MinimizeOnClose { get; set; }

  /// <summary>
  /// When true, minimizing the settings window hides it to the notification area
  /// instead of leaving it on the taskbar.
  /// </summary>
  public bool MinimizeToTrayOnMinimize { get; set; }

  /// <summary>When true, the settings window stays above other windows.</summary>
  public bool AlwaysOnTop { get; set; }

  /// <summary>
  /// Name of the active colour theme (see <see cref="ThemeCatalog"/>). Unknown
  /// names are repaired to the default theme on normalize.
  /// </summary>
  public string Theme { get; set; } = ThemeCatalog.DefaultName;

  public uint HotkeyModifiers { get; set; } = HotkeyDefaults.Modifiers;

  public uint HotkeyVirtualKey { get; set; } = HotkeyDefaults.VirtualKey;

  /// <summary>Shortcut that cycles the overlay to the next display.</summary>
  public uint MonitorHotkeyModifiers { get; set; } = HotkeyDefaults.MonitorSwitchModifiers;

  public uint MonitorHotkeyVirtualKey { get; set; } = HotkeyDefaults.MonitorSwitchVirtualKey;

  /// <summary>Shortcut that cycles the overlay through its preset positions.</summary>
  public uint PositionHotkeyModifiers { get; set; } = HotkeyDefaults.PositionSwitchModifiers;

  public uint PositionHotkeyVirtualKey { get; set; } = HotkeyDefaults.PositionSwitchVirtualKey;

  public AppSettings Clone()
  {
    var clone = (AppSettings)MemberwiseClone();
    clone.Colors = (Colors ?? new OverlayColors()).Clone();
    clone.OverlayBorderThickness = OverlayBorderThickness;
    clone.OverlayItems = OverlayItems is null
        ? OverlayItemCatalog.CreateDefaults()
        : OverlayItems.ToDictionary(
            pair => pair.Key,
            pair => pair.Value?.Clone() ?? new OverlayItemSettings(),
            StringComparer.Ordinal);
    clone.OverlayItemOrder = OverlayItemOrder is null
        ? OverlayItemCatalog.Definitions.Select(d => d.Id).ToList()
        : new List<string>(OverlayItemOrder);
    return clone;
  }

  // The only modifier bits RegisterHotKey accepts (MOD_NOREPEAT is added at
  // registration time, not stored in settings).
  private const uint ValidHotkeyModifiers =
      NativeMethods.MOD_ALT | NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT | NativeMethods.MOD_WIN;

  public void Normalize()
  {
    // Migration for settings files written before the explicit
    // OverlayCustomPositionSet flag existed, when a negative coordinate
    // meant "not set yet": any file holding a real position adopted it.
    if (!OverlayCustomPositionSet && OverlayCustomX >= 0 && OverlayCustomY >= 0)
    {
      OverlayCustomPositionSet = true;
    }

    // Defensive against hand-edited JSON deserialized as a number: a value
    // outside the defined enum range would never match a dropdown entry.
    if (!Enum.IsDefined(OverlayCorner))
    {
      OverlayCorner = OverlayCorner.TopLeft;
    }

    Theme = ThemeCatalog.Normalize(Theme);

    OverlayOpacity = Math.Clamp(OverlayOpacity, 0.0, 1.0);
    OverlayScalePercent = Math.Clamp(OverlayScalePercent, 25, 300);
    OverlayBorderThickness = Math.Clamp(OverlayBorderThickness, 1, 8);
    HideOverlayFadeAwayMs = Math.Max(0, HideOverlayFadeAwayMs);
    HideOverlayReappearDelayMs = Math.Max(0, HideOverlayReappearDelayMs);
    UpdateIntervalMs = NormalizeUpdateInterval(UpdateIntervalMs);

    Colors ??= new OverlayColors();
    Colors.Normalize();

    OverlayItems = OverlayItemCatalog.Normalize(OverlayItems);

    OverlayItemOrder = OverlayItemCatalog.NormalizeOrder(OverlayItemOrder);

    (HotkeyModifiers, HotkeyVirtualKey) = ValidateHotkey(
        HotkeyModifiers, HotkeyVirtualKey,
        HotkeyDefaults.Modifiers, HotkeyDefaults.VirtualKey);
    (MonitorHotkeyModifiers, MonitorHotkeyVirtualKey) = ValidateHotkey(
        MonitorHotkeyModifiers, MonitorHotkeyVirtualKey,
        HotkeyDefaults.MonitorSwitchModifiers, HotkeyDefaults.MonitorSwitchVirtualKey);
    (PositionHotkeyModifiers, PositionHotkeyVirtualKey) = ValidateHotkey(
        PositionHotkeyModifiers, PositionHotkeyVirtualKey,
        HotkeyDefaults.PositionSwitchModifiers, HotkeyDefaults.PositionSwitchVirtualKey);

    // Duplicate resolution: two actions cannot share one combination. A
    // binding colliding with an earlier binding in cycle order
    // (toggle -> monitor -> position) is re-homed to the first factory
    // default no earlier binding holds, starting from its own default and
    // walking the same fixed cycle. The three defaults are distinct
    // combinations and at most two bindings precede any one of them, so
    // at least one default is always free — the resolution can never
    // leave a duplicate behind.
    var adopted = new List<(uint Modifiers, uint VirtualKey)>
    {
      (HotkeyModifiers, HotkeyVirtualKey)
    };

    var monitor = ResolveDuplicate(1, adopted, MonitorHotkeyModifiers, MonitorHotkeyVirtualKey);
    MonitorHotkeyModifiers = monitor.Modifiers;
    MonitorHotkeyVirtualKey = monitor.VirtualKey;
    adopted.Add(monitor);

    var position = ResolveDuplicate(2, adopted, PositionHotkeyModifiers, PositionHotkeyVirtualKey);
    PositionHotkeyModifiers = position.Modifiers;
    PositionHotkeyVirtualKey = position.VirtualKey;
  }

  /// <summary>
  /// Snaps a polling interval to the nearest 100 ms (0.1 s) step, rounding
  /// midpoints away from zero, then clamps it to 200-2000 ms.
  /// </summary>
  public static int NormalizeUpdateInterval(int milliseconds)
  {
    return Math.Clamp(
        (int)Math.Round(milliseconds / (double)UpdateIntervalStepMs, MidpointRounding.AwayFromZero) * UpdateIntervalStepMs,
        MinUpdateIntervalMs,
        MaxUpdateIntervalMs);
  }

  /// <summary>
  /// Strips modifier bits Windows cannot register and restores a binding's
  /// defaults when nothing registerable is left (no modifier bit or a zero
  /// virtual key covers the old zero-VK repair as a special case).
  /// </summary>
  private static (uint Modifiers, uint VirtualKey) ValidateHotkey(
      uint modifiers,
      uint virtualKey,
      uint defaultModifiers,
      uint defaultVirtualKey)
  {
    modifiers &= ValidHotkeyModifiers;

    if (modifiers == 0 || virtualKey == 0)
    {
      modifiers = defaultModifiers;
      virtualKey = defaultVirtualKey;
    }

    return (modifiers, virtualKey);
  }

  /// <summary>
  /// Returns the binding unchanged when no earlier binding holds it;
  /// otherwise re-homes it to the first free factory default, starting
  /// from the binding's own (<paramref name="bindingIndex"/>) and walking
  /// the fixed toggle -> monitor -> position cycle. The three defaults
  /// are distinct combinations and at most two earlier bindings exist, so
  /// a free default is always found.
  /// </summary>
  private static (uint Modifiers, uint VirtualKey) ResolveDuplicate(
      int bindingIndex,
      IReadOnlyList<(uint Modifiers, uint VirtualKey)> earlier,
      uint modifiers,
      uint virtualKey)
  {
    if (!Collides(earlier, modifiers, virtualKey))
    {
      return (modifiers, virtualKey);
    }

    var defaults = new (uint Modifiers, uint VirtualKey)[]
    {
      (HotkeyDefaults.Modifiers, HotkeyDefaults.VirtualKey),
      (HotkeyDefaults.MonitorSwitchModifiers, HotkeyDefaults.MonitorSwitchVirtualKey),
      (HotkeyDefaults.PositionSwitchModifiers, HotkeyDefaults.PositionSwitchVirtualKey)
    };

    for (var step = 0; step < defaults.Length; step++)
    {
      var candidate = defaults[(bindingIndex + step) % defaults.Length];

      if (!Collides(earlier, candidate.Modifiers, candidate.VirtualKey))
      {
        return candidate;
      }
    }

    // Unreachable: two earlier bindings can block at most two of the
    // three distinct defaults, so one is always free.
    return (modifiers, virtualKey);
  }

  private static bool Collides(
      IReadOnlyList<(uint Modifiers, uint VirtualKey)> bindings,
      uint modifiers,
      uint virtualKey)
  {
    for (var i = 0; i < bindings.Count; i++)
    {
      if (bindings[i].Modifiers == modifiers && bindings[i].VirtualKey == virtualKey)
      {
        return true;
      }
    }

    return false;
  }
}

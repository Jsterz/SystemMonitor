using System.Drawing;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using SystemMonitor.Interop;
using SystemMonitor.Models;
using Forms = System.Windows.Forms;

namespace SystemMonitor.Services;

public sealed record ScreenInfo(
    string DeviceName,
    string FriendlyName,
    Rectangle Bounds,
    bool IsPrimary,
    uint DpiX,
    uint DpiY)
{
  public double ScaleX => DpiX / 96.0;

  public double ScaleY => DpiY / 96.0;

  public string DisplayName
  {
    get
    {
      var suffix = IsPrimary ? " · Primary" : string.Empty;
      return $"{FriendlyName} — {Bounds.Width}×{Bounds.Height}{suffix}";
    }
  }

  public MonitorOption ToOption() => new(DeviceName, DisplayName, IsPrimary);
}

public static class MonitorEnumerator
{
  // Enumerating displays costs several P/Invokes per screen (friendly
  // name + DPI), and Resolve() runs on the overlay layout path. Cache the
  // result; it is invalidated when Windows reports a display change, when
  // a window's DPI changes (see OverlayWindow), or on explicit refresh.
  private static readonly object CacheGate = new();
  private static IReadOnlyList<ScreenInfo>? _cachedScreens;

  static MonitorEnumerator()
  {
    SystemEvents.DisplaySettingsChanged += (_, _) => InvalidateCache();
  }

  public static void InvalidateCache()
  {
    lock (CacheGate)
    {
      _cachedScreens = null;
    }
  }

  public static IReadOnlyList<ScreenInfo> GetScreens(bool forceRefresh = false)
  {
    lock (CacheGate)
    {
      if (!forceRefresh && _cachedScreens is not null)
      {
        return _cachedScreens;
      }

      _cachedScreens = EnumerateScreens();
      return _cachedScreens;
    }
  }

  private static List<ScreenInfo> EnumerateScreens()
  {
    var result = new List<ScreenInfo>();

    foreach (var screen in Forms.Screen.AllScreens)
    {
      var friendlyName = GetFriendlyName(screen.DeviceName);
      var (dpiX, dpiY) = GetDpi(screen.Bounds);

      result.Add(new ScreenInfo(
          screen.DeviceName,
          friendlyName,
          screen.Bounds,
          screen.Primary,
          dpiX,
          dpiY));
    }

    return result
        .OrderByDescending(s => s.IsPrimary)
        .ThenBy(s => s.Bounds.Left)
        .ThenBy(s => s.Bounds.Top)
        .ToList();
  }

  public static ScreenInfo Resolve(string? deviceName)
  {
    var screens = GetScreens();

    if (!string.IsNullOrWhiteSpace(deviceName))
    {
      var match = screens.FirstOrDefault(s =>
          string.Equals(s.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase));

      if (match is not null)
      {
        return match;
      }
    }

    return screens.FirstOrDefault(s => s.IsPrimary)
        ?? screens.FirstOrDefault()
        ?? new ScreenInfo(
            string.Empty,
            "Primary display",
            Forms.Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080),
            true,
            96,
            96);
  }

  private static string GetFriendlyName(string deviceName)
  {
    var monitor = new NativeMethods.DISPLAY_DEVICE
    {
      cb = Marshal.SizeOf<NativeMethods.DISPLAY_DEVICE>()
    };

    if (NativeMethods.EnumDisplayDevices(deviceName, 0, ref monitor, 0) &&
        !string.IsNullOrWhiteSpace(monitor.DeviceString))
    {
      return monitor.DeviceString.Trim();
    }

    for (uint i = 0; ; i++)
    {
      var adapter = new NativeMethods.DISPLAY_DEVICE
      {
        cb = Marshal.SizeOf<NativeMethods.DISPLAY_DEVICE>()
      };

      if (!NativeMethods.EnumDisplayDevices(null, i, ref adapter, 0))
      {
        break;
      }

      if (string.Equals(adapter.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase) &&
          !string.IsNullOrWhiteSpace(adapter.DeviceString))
      {
        return adapter.DeviceString.Trim();
      }
    }

    return deviceName.Replace(@"\\.\", string.Empty);
  }

  private static (uint DpiX, uint DpiY) GetDpi(Rectangle bounds)
  {
    try
    {
      var point = new NativeMethods.POINT
      {
        X = bounds.Left + (bounds.Width / 2),
        Y = bounds.Top + (bounds.Height / 2)
      };

      var monitor = NativeMethods.MonitorFromPoint(point, NativeMethods.MONITOR_DEFAULTTONEAREST);
      if (monitor != IntPtr.Zero &&
          NativeMethods.GetDpiForMonitor(
              monitor,
              NativeMethods.MDT_EFFECTIVE_DPI,
              out var dpiX,
              out var dpiY) == 0)
      {
        return (dpiX, dpiY);
      }
    }
    catch
    {
      // GetDpiForMonitor is unavailable before Windows 8.1.
    }

    return (96, 96);
  }
}

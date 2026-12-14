using System.Globalization;
using System.Management;
using SystemMonitor.Interop;

namespace SystemMonitor.Services;

public sealed class CpuUsageReader
{
  private ulong _previousIdle;
  private ulong _previousKernel;
  private ulong _previousUser;
  private bool _hasPrevious;

  public double GetUsagePercent()
  {
    if (!NativeMethods.GetSystemTimes(out var idleTime, out var kernelTime, out var userTime))
    {
      return 0;
    }

    var idle = ToUInt64(idleTime);
    var kernel = ToUInt64(kernelTime);
    var user = ToUInt64(userTime);

    if (!_hasPrevious)
    {
      _previousIdle = idle;
      _previousKernel = kernel;
      _previousUser = user;
      _hasPrevious = true;
      return 0;
    }

    var idleDelta = idle - _previousIdle;
    var kernelDelta = kernel - _previousKernel;
    var userDelta = user - _previousUser;

    _previousIdle = idle;
    _previousKernel = kernel;
    _previousUser = user;

    var total = kernelDelta + userDelta;
    if (total == 0)
    {
      return 0;
    }

    var busy = total > idleDelta ? total - idleDelta : 0;
    return Math.Clamp(busy * 100.0 / total, 0.0, 100.0);
  }

  private static ulong ToUInt64(NativeMethods.FILETIME value) =>
      ((ulong)value.dwHighDateTime << 32) | value.dwLowDateTime;
}

public readonly record struct MemoryReading(
    double UsedGb,
    double TotalGb,
    double UsagePercent,
    int? SpeedMhz);

public static class MemoryReader
{
  private static readonly object SpeedGate = new();
  private static int? _cachedSpeedMhz;
  private static DateTime _nextSpeedRetryUtc = DateTime.MinValue;

  public static MemoryReading Read()
  {
    var status = new NativeMethods.MEMORYSTATUSEX
    {
      dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MEMORYSTATUSEX>()
    };

    if (!NativeMethods.GlobalMemoryStatusEx(ref status) || status.ullTotalPhys == 0)
    {
      return default;
    }

    const double bytesPerGb = 1024.0 * 1024.0 * 1024.0;
    var total = status.ullTotalPhys / bytesPerGb;
    var used = (status.ullTotalPhys - status.ullAvailPhys) / bytesPerGb;
    var percent = status.ullTotalPhys > 0
        ? (status.ullTotalPhys - status.ullAvailPhys) * 100.0 / status.ullTotalPhys
        : 0.0;

    return new MemoryReading(
        used,
        total,
        Math.Clamp(percent, 0.0, 100.0),
        ReadSpeedMhz());
  }

  /// <summary>
  /// The speed the memory is actually running at, from WMI. Queried once and
  /// cached (the speed cannot change without a reboot or BIOS change); a
  /// failed query is retried after a delay instead of on every tick.
  /// </summary>
  private static int? ReadSpeedMhz()
  {
    lock (SpeedGate)
    {
      if (_cachedSpeedMhz.HasValue)
      {
        return _cachedSpeedMhz;
      }

      if (DateTime.UtcNow < _nextSpeedRetryUtc)
      {
        return null;
      }

      try
      {
        var speeds = new List<int>();

        using var searcher = new ManagementObjectSearcher(
            "SELECT ConfiguredClockSpeed, Speed FROM Win32_PhysicalMemory");
        using var results = searcher.Get();

        foreach (ManagementObject stick in results)
        {
          using (stick)
          {
            // ConfiguredClockSpeed is the rate the stick is running at now;
            // fall back to the rated Speed when it is unavailable.
            var speed = GetIntProperty(stick, "ConfiguredClockSpeed")
                ?? GetIntProperty(stick, "Speed");
            if (speed is > 0)
            {
              speeds.Add(speed.Value);
            }
          }
        }

        if (speeds.Count > 0)
        {
          // Sticks normally all report the same speed. If they differ, show
          // the most common speed (the lowest on a tie), which is the rate
          // the memory subsystem is effectively running at.
          _cachedSpeedMhz = speeds
              .GroupBy(speed => speed)
              .OrderByDescending(group => group.Count())
              .ThenBy(group => group.Key)
              .First()
              .Key;
        }
        else
        {
          _nextSpeedRetryUtc = DateTime.UtcNow.AddSeconds(30);
        }

        return _cachedSpeedMhz;
      }
      catch
      {
        _nextSpeedRetryUtc = DateTime.UtcNow.AddSeconds(30);
        return null;
      }
    }
  }

  private static int? GetIntProperty(ManagementObject stick, string propertyName)
  {
    try
    {
      var value = stick[propertyName];
      return value is null
          ? null
          : Convert.ToInt32(value, CultureInfo.InvariantCulture);
    }
    catch
    {
      return null;
    }
  }
}

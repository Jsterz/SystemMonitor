using System.Globalization;

namespace SystemMonitor;

/// <summary>Formats cleanup sizes for display.</summary>
public static class CleanupFormat
{
  private static readonly string[] Units = ["KB", "MB", "GB", "TB"];

  /// <summary>
  /// Formats a byte count using binary units (KB, MB, GB, TB) with at most one decimal
  /// place. Zero or negative values return "0 B".
  /// </summary>
  public static string FormatBytes(long bytes)
  {
    if (bytes <= 0)
    {
      return "0 B";
    }

    if (bytes < 1024)
    {
      return $"{bytes} B";
    }

    var value = (double)bytes;
    var unitIndex = 0;
    value /= 1024;
    while (value >= 1024 && unitIndex < Units.Length - 1)
    {
      value /= 1024;
      unitIndex++;
    }

    return $"{value.ToString("0.#", CultureInfo.InvariantCulture)} {Units[unitIndex]}";
  }

  /// <summary>
  /// Formats memory usage as RAM with optional VRAM in parentheses when both are present,
  /// or just VRAM when only VRAM is held. Returns empty when no memory is reported.
  /// </summary>
  public static string FormatUsage(long ramBytes, long vramBytes)
  {
    if (vramBytes <= 0)
    {
      return ramBytes > 0 ? FormatBytes(ramBytes) : "";
    }

    return ramBytes > 0
      ? $"{FormatBytes(ramBytes)} ({FormatBytes(vramBytes)} VRAM)"
      : $"{FormatBytes(vramBytes)} VRAM";
  }
}

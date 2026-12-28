namespace SystemMonitor.Models;

public sealed class SystemSnapshot
{
  public double CpuUsagePercent { get; init; }

  public double? CpuTempC { get; init; }

  public double? CpuClockMhz { get; init; }

  public string? CpuName { get; init; }

  public double? GpuUsagePercent { get; init; }

  public double? GpuTempC { get; init; }

  public double? GpuClockMhz { get; init; }

  public double? GpuVramUsedMb { get; init; }

  public double? GpuVramTotalMb { get; init; }

  public double? GpuVramTempC { get; init; }

  public double? GpuFanRpm { get; init; }

  public double? GpuPowerW { get; init; }

  public string? GpuName { get; init; }

  /// <summary>True when <see cref="GpuName"/> is integrated graphics (iGPU), not a discrete card.</summary>
  public bool GpuIsIntegrated { get; init; }

  /// <summary>System / motherboard / GPU fan speed in RPM, when a fan sensor is available.</summary>
  public double? FanRpm { get; init; }

  /// <summary>All detected GPUs, for multi-GPU overlay items.</summary>
  public IReadOnlyList<GpuStats> Gpus { get; init; } = Array.Empty<GpuStats>();

  /// <summary>
  /// Optional overlay item ids the current hardware can supply. Null means
  /// unknown, which callers treat as all items supported.
  /// </summary>
  public IReadOnlySet<string>? AvailableOverlayItems { get; init; }

  public double RamUsedGb { get; init; }

  public double RamTotalGb { get; init; }

  public int? RamSpeedMhz { get; init; }

  /// <summary>Static PC identity: OS, system model, base board and BIOS version.</summary>
  public string? OsName { get; init; }

  public string? SystemModel { get; init; }

  public string? BaseBoard { get; init; }

  public string? BiosVersion { get; init; }

  public double? FpsCurrent { get; init; }

  public double? FpsAverage { get; init; }

  public double? FpsOnePercentLow { get; init; }

  public double? FpsFrameTimeMs { get; init; }

  public double? FpsPointOnePercentLow { get; init; }

  public string? FpsProcessName { get; init; }

  public HardwareDiagnostics? HardwareDiagnostics { get; init; }

  public string HardwareStatus { get; init; } = string.Empty;

  public string FpsStatus { get; init; } = string.Empty;

  public double RamUsagePercent =>
      RamTotalGb > 0 ? Math.Clamp(RamUsedGb / RamTotalGb * 100.0, 0.0, 100.0) : 0.0;
}

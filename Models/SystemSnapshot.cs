namespace SystemMonitor.Models;

public sealed class SystemSnapshot
{
  public DateTime Timestamp { get; init; } = DateTime.Now;

  public double CpuUsagePercent { get; init; }

  public double? CpuTempC { get; init; }

  public string? CpuName { get; init; }

  public double? GpuUsagePercent { get; init; }

  public double? GpuTempC { get; init; }

  public string? GpuName { get; init; }

  /// <summary>True when <see cref="GpuName"/> is integrated graphics (iGPU), not a discrete card.</summary>
  public bool GpuIsIntegrated { get; init; }

  public double RamUsedGb { get; init; }

  public double RamTotalGb { get; init; }

  public int? RamSpeedMhz { get; init; }

  public double? FpsCurrent { get; init; }

  public double? FpsAverage { get; init; }

  public double? FpsOnePercentLow { get; init; }

  public string? FpsProcessName { get; init; }

  public string HardwareStatus { get; init; } = string.Empty;

  public string FpsStatus { get; init; } = string.Empty;

  public double RamUsagePercent =>
      RamTotalGb > 0 ? Math.Clamp(RamUsedGb / RamTotalGb * 100.0, 0.0, 100.0) : 0.0;

  public static SystemSnapshot Empty { get; } = new()
  {
    HardwareStatus = "Starting…",
    FpsStatus = "Starting…"
  };
}

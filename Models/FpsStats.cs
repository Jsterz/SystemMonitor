namespace SystemMonitor.Models;

public readonly record struct FpsStats(
    double? Current,
    double? Average,
    double? OnePercentLow,
    string? ProcessName)
{
  public static readonly FpsStats Empty = new(null, null, null, null);
}

namespace SystemMonitor.Models;

/// <summary>Live readings for one physical GPU (for multi-GPU overlay items).</summary>
public sealed record GpuStats(
    string Name,
    bool IsIntegrated,
    double? UsagePercent,
    double? TempC,
    double? ClockMhz,
    double? VramUsedMb,
    double? VramTotalMb,
    double? FanRpm,
    double? VramTempC = null,
    double? PowerW = null);

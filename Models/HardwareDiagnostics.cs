namespace SystemMonitor.Models;

public enum CpuTempUnavailableReason
{
  None,
  PawnIoNotInstalled,
  PawnIoOutdated,
  SensorNotExposed
}

public sealed record HardwareDiagnostics(
    bool PawnIoInstalled = false,
    Version? PawnIoVersion = null,
    CpuTempUnavailableReason CpuTempReason = CpuTempUnavailableReason.None)
{
  public static HardwareDiagnostics Unknown { get; } = new();
}

public static class HardwareDiagnosticsText
{
  private const string PawnIoInstallCommand = "Run \"winget install namazso.PawnIO\", then restart System Monitor.";
  private const string PawnIoUpgradeCommand = "Run \"winget upgrade namazso.PawnIO\", then restart System Monitor.";
  private const string SensorNotExposedAdvice =
      "Restart System Monitor, update PawnIO, or check whether security software blocks the driver.";

  public static CpuTempUnavailableReason ResolveCpuTempReason(
      bool temperatureAvailable,
      bool pawnIoInstalled,
      Version? pawnIoVersion)
  {
    if (temperatureAvailable)
    {
      return CpuTempUnavailableReason.None;
    }

    if (!pawnIoInstalled)
    {
      return CpuTempUnavailableReason.PawnIoNotInstalled;
    }

    if (pawnIoVersion is { Major: < 2 })
    {
      return CpuTempUnavailableReason.PawnIoOutdated;
    }

    return CpuTempUnavailableReason.SensorNotExposed;
  }

  public static string CpuSensorNotice(HardwareDiagnostics? diagnostics, bool cpuClockAvailable)
  {
    if (diagnostics is null)
    {
      return string.Empty;
    }

    if (diagnostics.CpuTempReason == CpuTempUnavailableReason.None && cpuClockAvailable)
    {
      return string.Empty;
    }

    var subject = cpuClockAvailable ? "CPU temperature" : "CPU temperature and clock";
    var verb = cpuClockAvailable ? "is" : "are";

    return diagnostics.CpuTempReason switch
    {
      CpuTempUnavailableReason.PawnIoNotInstalled =>
          $"{subject} {verb} hidden because the PawnIO kernel driver is not installed. {PawnIoInstallCommand}",
      CpuTempUnavailableReason.PawnIoOutdated =>
          $"{subject} {verb} hidden because PawnIO is outdated. {PawnIoUpgradeCommand}",
      CpuTempUnavailableReason.SensorNotExposed =>
          $"{subject} {verb} still unavailable even though PawnIO is installed. {SensorNotExposedAdvice}",
      _ => cpuClockAvailable
          ? string.Empty
          : "CPU clock is unavailable from both LibreHardwareMonitor and Windows power information."
    };
  }
}

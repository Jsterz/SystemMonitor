using SystemMonitor.Models;
using SystemMonitor.Services;
using Xunit;

namespace SystemMonitor.Tests;

public sealed class HardwareMonitorServiceTests
{
  [Fact]
  public void OrderWithDisplayedFirst_PutsDisplayedGpuBeforeDetectionOrder()
  {
    var integrated = new GpuStats("AMD Radeon(TM) Graphics", true, 12, 48, 1800, 512, 2048, null);
    var discrete = new GpuStats("NVIDIA GeForce RTX 5070 Ti", false, 58, 54, 2640, 8420, 16303, 1420);

    var ordered = HardwareMonitorService.OrderWithDisplayedFirst(
        new[] { integrated, discrete },
        discrete);

    Assert.Same(discrete, ordered[0]);
    Assert.Same(integrated, ordered[1]);
  }

  [Fact]
  public void OrderWithDisplayedFirst_LeavesOrderWhenDisplayedIsMissing()
  {
    var first = new GpuStats("GPU A", false, 1, 30, 1000, 0, 0, null);
    var second = new GpuStats("GPU B", false, 2, 31, 1000, 0, 0, null);

    var ordered = HardwareMonitorService.OrderWithDisplayedFirst(
        new[] { first, second },
        displayed: null);

    Assert.Equal(new[] { first, second }, ordered);
  }

  [Fact]
  public void AddGpuCapabilities_AddsOnlyAvailableDisplayedItems()
  {
    var available = new HashSet<string>(StringComparer.Ordinal);

    HardwareMonitorService.AddGpuCapabilities(
        available,
        usageId: "gpu",
        prefix: "gpu",
        usagePercent: 42,
        tempC: null,
        clockMhz: 2100,
        vramUsedMb: 1024,
        vramTotalMb: 8192,
        vramTempC: 60,
        fanRpm: null,
        includeVramTemp: true);

    Assert.Equal(
        new[] { "gpu", "gpu.clock", "gpu.vram", "gpu.vramtemp" },
        available.OrderBy(x => x, StringComparer.Ordinal));
  }

  [Fact]
  public void AddGpuCapabilities_SecondGpuOmitsVramTempAndUnavailableValues()
  {
    var available = new HashSet<string>(StringComparer.Ordinal);

    HardwareMonitorService.AddGpuCapabilities(
        available,
        usageId: "gpu2.usage",
        prefix: "gpu2",
        usagePercent: null,
        tempC: 55,
        clockMhz: null,
        vramUsedMb: 512,
        vramTotalMb: null,
        vramTempC: 70,
        fanRpm: 1400,
        includeVramTemp: false);

    Assert.Equal(
        new[] { "gpu2.fan", "gpu2.temp" },
        available.OrderBy(x => x, StringComparer.Ordinal));
  }

  [Fact]
  public void SelectGpuPowerW_PrefersGpuPackageBoardOrPowerSensor()
  {
    var result = HardwareMonitorService.SelectGpuPowerW(new (string, double?)[]
    {
      ("GPU Fan", 5),
      ("GPU Power", 210),
      ("GPU Package", 205),
      ("Board Power", 190)
    });

    Assert.Equal(210, result);
  }

  [Fact]
  public void SelectGpuPowerW_FallsBackToAnyGpuSensor()
  {
    var result = HardwareMonitorService.SelectGpuPowerW(new (string, double?)[]
    {
      ("System Power", 80),
      ("GPU Total", 145)
    });

    Assert.Equal(145, result);
  }

  [Fact]
  public void SelectGpuPowerW_FallsBackToFirstValidSensor()
  {
    var result = HardwareMonitorService.SelectGpuPowerW(new (string, double?)[]
    {
      ("System Power", 80),
      ("PSU Power", 300)
    });

    Assert.Equal(80, result);
  }

  [Fact]
  public void SelectGpuPowerW_RejectsValuesOutsideRange()
  {
    var result = HardwareMonitorService.SelectGpuPowerW(new (string, double?)[]
    {
      ("GPU Power", -1),
      ("GPU Board", 1001),
      ("GPU Package", null)
    });

    Assert.Null(result);
  }

  [Fact]
  public void AddGpuCapabilities_AddsPowerWhenAvailable()
  {
    var available = new HashSet<string>(StringComparer.Ordinal);

    HardwareMonitorService.AddGpuCapabilities(
        available,
        usageId: "gpu",
        prefix: "gpu",
        usagePercent: 42,
        tempC: null,
        clockMhz: null,
        vramUsedMb: null,
        vramTotalMb: null,
        vramTempC: null,
        fanRpm: null,
        includeVramTemp: true,
        powerW: 210);

    Assert.Contains("gpu.power", available);
  }

  [Fact]
  public void ConvertTenthsKelvinToCelsius_ConvertsValidReading()
  {
    var result = CpuTemperatureReader.ConvertTenthsKelvinToCelsius(2981.5);

    Assert.NotNull(result);
    Assert.Equal(25.0, result!.Value, 6);
  }

  [Fact]
  public void ConvertTenthsKelvinToCelsius_ReturnsNullWhenTooCold()
  {
    Assert.Null(CpuTemperatureReader.ConvertTenthsKelvinToCelsius(2731.5));
  }

  [Fact]
  public void ConvertTenthsKelvinToCelsius_ReturnsNullWhenTooHot()
  {
    Assert.Null(CpuTemperatureReader.ConvertTenthsKelvinToCelsius(4241.5));
  }

  [Theory]
  [InlineData(2741.5, 1.0)]
  [InlineData(4231.5, 150.0)]
  public void ConvertTenthsKelvinToCelsius_AcceptsInclusiveBounds(double raw, double expected)
  {
    var result = CpuTemperatureReader.ConvertTenthsKelvinToCelsius(raw);

    Assert.NotNull(result);
    Assert.Equal(expected, result!.Value, 6);
  }

  [Fact]
  public void Reset_OnFreshService_DoesNotThrowAndDisposeIsSafe()
  {
    using var service = new HardwareMonitorService();

    service.Reset();
    service.Reset(TimeSpan.FromMinutes(1));
  }

  [Fact]
  public void CreateDiagnostics_TemperaturePresentWithoutPawnIo_ReportsNone()
  {
    var diagnostics = HardwareMonitorService.CreateDiagnostics(55.0, pawnIoVersion: null);

    Assert.Equal(CpuTempUnavailableReason.None, diagnostics.CpuTempReason);
    Assert.False(diagnostics.PawnIoInstalled);
  }

  [Fact]
  public void CreateDiagnostics_MissingTemperatureWithoutPawnIo_ReportsNotInstalled()
  {
    var diagnostics = HardwareMonitorService.CreateDiagnostics(null, pawnIoVersion: null);

    Assert.Equal(CpuTempUnavailableReason.PawnIoNotInstalled, diagnostics.CpuTempReason);
    Assert.False(diagnostics.PawnIoInstalled);
  }

  [Fact]
  public void CreateDiagnostics_MissingTemperatureWithOldPawnIo_ReportsOutdated()
  {
    var diagnostics = HardwareMonitorService.CreateDiagnostics(null, new Version(1, 2, 0));

    Assert.Equal(CpuTempUnavailableReason.PawnIoOutdated, diagnostics.CpuTempReason);
    Assert.True(diagnostics.PawnIoInstalled);
  }

  [Fact]
  public void CreateDiagnostics_MissingTemperatureWithCurrentPawnIo_ReportsSensorNotExposed()
  {
    var diagnostics = HardwareMonitorService.CreateDiagnostics(null, new Version(2, 2, 0));

    Assert.Equal(CpuTempUnavailableReason.SensorNotExposed, diagnostics.CpuTempReason);
    Assert.True(diagnostics.PawnIoInstalled);
    Assert.Equal("2.2.0", diagnostics.PawnIoVersion?.ToString());
  }
}

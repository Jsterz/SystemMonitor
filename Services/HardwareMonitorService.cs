using LibreHardwareMonitor.Hardware;
using SystemMonitor.Models;

namespace SystemMonitor.Services;

public readonly record struct HardwareReading(
    double? CpuTempC,
    string? CpuName,
    double? GpuUsagePercent,
    double? GpuTempC,
    string? GpuName,
    string Status,
    bool CpuDetected,
    bool GpuDetected,
    bool GpuIsIntegrated,
    double? CpuClockMhz = null,
    double? FanRpm = null,
    double? GpuClockMhz = null,
    double? GpuVramUsedMb = null,
    double? GpuVramTotalMb = null,
    double? GpuFanRpm = null,
    IReadOnlyList<GpuStats>? Gpus = null,
    double? GpuVramTempC = null);

public sealed class HardwareMonitorService : IDisposable
{
  // The external (discrete) GPU is displayed by default. Another GPU only
  // takes over the overlay when the external one is effectively idle
  // (at or below this load) and the other GPU is materially busier than it.
  private const double GpuIdleThresholdPercent = 5.0;
  private const double GpuHeavierMarginPercent = 5.0;

  private readonly object _gate = new();
  private Computer? _computer;
  private IHardware? _cpu;
  private readonly List<IHardware> _gpus = new();
  private readonly List<IHardware> _extraHardware = new();
  private IHardware? _primaryGpu;
  private bool _opened;
  private DateTime _nextRetryUtc = DateTime.MinValue;
  private string _status = "Starting hardware sensors…";
  private bool _disposed;
  private double? _lastCpuTempC;
  private DateTime _lastCpuTempUtc = DateTime.MinValue;

  public HardwareReading Read()
  {
    lock (_gate)
    {
      if (_disposed)
      {
        return new HardwareReading(null, null, null, null, null, "Stopped", false, false, false);
      }

      EnsureOpen();

      if (!_opened || _computer is null)
      {
        return new HardwareReading(null, null, null, null, null, _status, false, false, false);
      }

      try
      {
        UpdateHardware(_cpu);

        foreach (var gpu in _gpus)
        {
          UpdateHardware(gpu);
        }

        foreach (var hardware in _extraHardware)
        {
          UpdateHardware(hardware);
        }

        var cpuTemp = ReadCpuTemperature();
        var cpuClock = ReadCpuClockMhz();
        var gpuReadings = _gpus
            .Select(gpu => new GpuReading(
                gpu,
                gpu.Name,
                ReadGpuUsage(gpu),
                ReadGpuTemperature(gpu),
                IsIntegratedGpu(gpu.Name),
                ReadGpuClockMhz(gpu),
                ReadGpuVramUsedMb(gpu),
                ReadGpuVramTotalMb(gpu),
                ReadGpuFanRpm(gpu),
                ReadGpuVramTempC(gpu)))
            .ToList();

        // _primaryGpu is the external GPU chosen when the sensors opened.
        // It stays on display unless it is idle while another GPU is busier.
        var preferredIndex = _primaryGpu is null
            ? -1
            : gpuReadings.FindIndex(g => ReferenceEquals(g.Hardware, _primaryGpu));
        var displayed = SelectDisplayedGpu(gpuReadings, preferredIndex);
        gpuReadings = OrderWithDisplayedFirst(gpuReadings, displayed);

        var fanRpm = ReadOverallFanRpm(gpuReadings);
        var gpus = gpuReadings
            .Select(g => new GpuStats(
                g.Name,
                g.IsIntegrated,
                g.UsagePercent,
                g.TempC,
                g.ClockMhz,
                g.VramUsedMb,
                g.VramTotalMb,
                g.FanRpm,
                g.VramTempC))
            .ToList();

        var status = BuildStatus(cpuTemp, gpuReadings);
        return new HardwareReading(
            cpuTemp,
            _cpu?.Name,
            displayed?.UsagePercent,
            displayed?.TempC,
            displayed?.Name,
            status,
            _cpu is not null,
            gpuReadings.Count > 0,
            displayed?.IsIntegrated ?? false,
            cpuClock,
            fanRpm,
            displayed?.ClockMhz,
            displayed?.VramUsedMb,
            displayed?.VramTotalMb,
            displayed?.FanRpm,
            gpus,
            displayed?.VramTempC);
      }
      catch (Exception)
      {
        CloseComputer();
        _nextRetryUtc = DateTime.UtcNow.AddSeconds(15);
        _status = "Hardware sensors unavailable. Retrying…";
        return new HardwareReading(null, null, null, null, null, _status, false, false, false);
      }
    }
  }

  private void EnsureOpen()
  {
    if (_opened || DateTime.UtcNow < _nextRetryUtc)
    {
      return;
    }

    try
    {
      var computer = new Computer
      {
        IsCpuEnabled = true,
        IsGpuEnabled = true,
        IsMemoryEnabled = false,
        IsMotherboardEnabled = true,
        IsControllerEnabled = true,
        IsNetworkEnabled = false,
        IsStorageEnabled = false,
        IsPsuEnabled = false,
        IsBatteryEnabled = false,
        IsPowerMonitorEnabled = false
      };

      computer.Open();
      _computer = computer;
      _cpu = computer.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu);
      _gpus.Clear();
      _gpus.AddRange(computer.Hardware.Where(h =>
          h.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel));
      _extraHardware.Clear();
      _extraHardware.AddRange(computer.Hardware.Where(h =>
          !ReferenceEquals(h, _cpu) && !_gpus.Contains(h)));
      _primaryGpu = SelectPrimaryGpu(_gpus);
      _opened = true;
      _status = "Hardware sensors connected.";
    }
    catch (Exception)
    {
      _nextRetryUtc = DateTime.UtcNow.AddSeconds(30);
      _status = "Hardware sensors unavailable. Click “Restart as administrator” if temperatures stay blank.";
      CloseComputer();
    }
  }

  private static IHardware? SelectPrimaryGpu(IReadOnlyList<IHardware> gpus)
  {
    // Prefer an external (discrete) GPU over integrated graphics: a discrete
    // NVIDIA GPU first, then discrete AMD, then discrete Intel (Arc), and
    // only then integrated AMD or Intel graphics.
    return gpus.FirstOrDefault(h => h.HardwareType == HardwareType.GpuNvidia)
        ?? gpus.FirstOrDefault(h =>
            h.HardwareType == HardwareType.GpuAmd && !IsIntegratedGpu(h.Name))
        ?? gpus.FirstOrDefault(h =>
            h.HardwareType == HardwareType.GpuIntel && !IsIntegratedGpu(h.Name))
        ?? gpus.FirstOrDefault(h => h.HardwareType == HardwareType.GpuAmd)
        ?? gpus.FirstOrDefault(h => h.HardwareType == HardwareType.GpuIntel)
        ?? gpus.FirstOrDefault();
  }

  /// <summary>
  /// Picks the GPU shown in the overlay. The preferred (external) GPU always
  /// wins while it is doing any real work; only when it is idle does the
  /// busiest other GPU take over, and only if it is materially busier, so
  /// near-idle readings on a second GPU do not make the overlay flip back
  /// and forth. A preferred GPU with no load sensor counts as idle.
  /// </summary>
  private static GpuReading? SelectDisplayedGpu(
      IReadOnlyList<GpuReading> readings,
      int preferredIndex)
  {
    if (readings.Count == 0)
    {
      return null;
    }

    if (preferredIndex < 0 || preferredIndex >= readings.Count)
    {
      preferredIndex = 0;
    }

    var preferred = readings[preferredIndex];
    var preferredUsage = preferred.UsagePercent;

    if (preferredUsage is > GpuIdleThresholdPercent)
    {
      return preferred;
    }

    GpuReading? challenger = null;
    for (var i = 0; i < readings.Count; i++)
    {
      if (i == preferredIndex || readings[i].UsagePercent is null)
      {
        continue;
      }

      if (challenger is null ||
          readings[i].UsagePercent > challenger.UsagePercent)
      {
        challenger = readings[i];
      }
    }

    if (challenger?.UsagePercent is not { } challengerUsage)
    {
      return preferred;
    }

    var preferredUsageValue = preferredUsage ?? 0;
    return challengerUsage > GpuIdleThresholdPercent
        && challengerUsage > preferredUsageValue + GpuHeavierMarginPercent
        ? challenger
        : preferred;
  }

  /// <summary>
  /// Puts the GPU currently shown by the overlay first so GPU 1 (the generic
  /// GPU rows) and GPU 2 (the gpu2.* items) always refer to different physical
  /// GPUs. Detection order is arbitrary (an integrated GPU often precedes the
  /// discrete card), so leaving it untouched made GPU 2 duplicate GPU 1.
  /// </summary>
  internal static List<T> OrderWithDisplayedFirst<T>(
      IReadOnlyList<T> readings,
      T? displayed)
      where T : class
  {
    var ordered = new List<T>(readings.Count);

    if (displayed is not null)
    {
      ordered.Add(displayed);
    }

    foreach (var reading in readings)
    {
      if (!ReferenceEquals(reading, displayed))
      {
        ordered.Add(reading);
      }
    }

    return ordered;
  }

  private static bool IsIntegratedGpu(string name)
  {
    if (string.IsNullOrWhiteSpace(name))
    {
      return false;
    }

    // Intel Arc cards are discrete despite being Intel-branded.
    if (name.Contains("Arc", StringComparison.OrdinalIgnoreCase))
    {
      return false;
    }

    // Every other Intel GPU is integrated: UHD/HD/Iris graphics, and newer
    // platforms that report only "Intel(R) Graphics" with no model number.
    if (name.Contains("Intel", StringComparison.OrdinalIgnoreCase))
    {
      return true;
    }

    return name.Contains("Radeon(TM) Graphics", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Radeon Graphics", StringComparison.OrdinalIgnoreCase)
        || (name.Contains("Vega", StringComparison.OrdinalIgnoreCase)
            && !name.Contains("RX Vega", StringComparison.OrdinalIgnoreCase))
        || name.Contains("UHD Graphics", StringComparison.OrdinalIgnoreCase)
        || name.Contains("HD Graphics", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Iris", StringComparison.OrdinalIgnoreCase);
  }

  private static void UpdateHardware(IHardware? hardware)
  {
    if (hardware is null)
    {
      return;
    }

    hardware.Update();

    foreach (var subHardware in hardware.SubHardware)
    {
      UpdateHardware(subHardware);
    }
  }

  private double? ReadCpuTemperature()
  {
    if (_cpu is null)
    {
      return null;
    }

    var sensors = _cpu.Sensors
        .Where(s => s.SensorType == SensorType.Temperature && IsValidTemperature(s.Value))
        .ToList();

    if (sensors.Count == 0)
    {
      return CachedCpuTemperature();
    }

    var best = sensors
        .OrderByDescending(s => TemperatureScore(s.Name))
        .First();

    if (best.Value is { } value)
    {
      _lastCpuTempC = value;
      _lastCpuTempUtc = DateTime.UtcNow;
      return value;
    }

    return CachedCpuTemperature();
  }

  /// <summary>
  /// Keeps the last good CPU temperature for a few seconds so a transient
  /// sensor read failure does not make the overlay flicker to “--”.
  /// </summary>
  private double? CachedCpuTemperature()
  {
    if (_lastCpuTempC.HasValue &&
        DateTime.UtcNow - _lastCpuTempUtc < TimeSpan.FromSeconds(10))
    {
      return _lastCpuTempC;
    }

    return null;
  }

  private static double? ReadGpuUsage(IHardware gpu)
  {
    var sensors = gpu.Sensors
        .Where(s => s.SensorType == SensorType.Load && s.Value.HasValue)
        .ToList();

    if (sensors.Count == 0)
    {
      return null;
    }

    var best = sensors.FirstOrDefault(s =>
                   s.Name.Contains("GPU Core", StringComparison.OrdinalIgnoreCase))
               ?? sensors.FirstOrDefault(s =>
                   s.Name.Contains("D3D", StringComparison.OrdinalIgnoreCase))
               ?? sensors[0];

    return Math.Clamp(best.Value!.Value, 0.0f, 100.0f);
  }

  private static double? ReadGpuTemperature(IHardware gpu)
  {
    var sensors = gpu.Sensors
        .Where(s => s.SensorType == SensorType.Temperature && IsValidTemperature(s.Value))
        .ToList();

    if (sensors.Count == 0)
    {
      return null;
    }

    var best = sensors.FirstOrDefault(s =>
                   s.Name.Contains("GPU Core", StringComparison.OrdinalIgnoreCase))
               ?? sensors.FirstOrDefault(s =>
                   s.Name.Contains("Edge", StringComparison.OrdinalIgnoreCase))
               ?? sensors[0];

    return best.Value;
  }

  private static bool IsValidTemperature(float? value) =>
      value.HasValue && value.Value > 1 && value.Value < 150;

  private double? ReadCpuClockMhz()
  {
    if (_cpu is null)
    {
      return null;
    }

    var clocks = EnumerateSensors(_cpu)
        .Where(s => s.SensorType == SensorType.Clock && s.Value is > 200 and < 7000)
        .ToList();

    if (clocks.Count == 0)
    {
      return null;
    }

    // Prefer core/package clocks over bus or memory clocks.
    var cores = clocks
        .Where(s =>
            s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase) ||
            s.Name.Contains("CPU", StringComparison.OrdinalIgnoreCase) ||
            s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase))
        .ToList();
    var candidates = cores.Count > 0 ? cores : clocks;
    return candidates.Max(s => (double)s.Value!.Value);
  }

  private static double? ReadGpuClockMhz(IHardware gpu)
  {
    var clocks = EnumerateSensors(gpu)
        .Where(s => s.SensorType == SensorType.Clock && s.Value is > 50 and < 6000)
        .Where(s => !s.Name.Contains("Memory", StringComparison.OrdinalIgnoreCase) &&
                    !s.Name.Contains("Video", StringComparison.OrdinalIgnoreCase))
        .ToList();

    if (clocks.Count == 0)
    {
      return null;
    }

    var core = clocks.FirstOrDefault(s =>
                   s.Name.Contains("GPU Core", StringComparison.OrdinalIgnoreCase) ||
                   s.Name.Contains("Graphics", StringComparison.OrdinalIgnoreCase) ||
                   s.Name.Equals("Core", StringComparison.OrdinalIgnoreCase))
               ?? clocks[0];
    return core.Value;
  }

  private static bool IsMemorySensorType(SensorType type)
  {
    if (type == SensorType.SmallData)
    {
      return true;
    }

    var name = type.ToString();
    return name is "MemoryUsed" or "MemoryAvailable" or "MemoryTotal";
  }

  private static double? ReadGpuVramUsedMb(IHardware gpu)
  {
    var sensors = EnumerateSensors(gpu)
        .Where(s => IsMemorySensorType(s.SensorType) && s.Value is > 0)
        .ToList();

    var used = sensors.FirstOrDefault(s =>
        s.SensorType.ToString() == "MemoryUsed" ||
        (s.Name.Contains("Memory", StringComparison.OrdinalIgnoreCase) &&
         s.Name.Contains("Used", StringComparison.OrdinalIgnoreCase)) ||
        (s.Name.Contains("VRAM", StringComparison.OrdinalIgnoreCase) &&
         s.Name.Contains("Used", StringComparison.OrdinalIgnoreCase)));
    return used?.Value;
  }

  private static double? ReadGpuVramTotalMb(IHardware gpu)
  {
    var sensors = EnumerateSensors(gpu)
        .Where(s => IsMemorySensorType(s.SensorType) && s.Value is > 0)
        .ToList();

    var total = sensors.FirstOrDefault(s =>
        s.SensorType.ToString() == "MemoryTotal" ||
        (s.Name.Contains("Memory", StringComparison.OrdinalIgnoreCase) &&
         s.Name.Contains("Total", StringComparison.OrdinalIgnoreCase)) ||
        (s.Name.Contains("VRAM", StringComparison.OrdinalIgnoreCase) &&
         s.Name.Contains("Total", StringComparison.OrdinalIgnoreCase)));
    return total?.Value;
  }

  private static double? ReadGpuVramTempC(IHardware gpu)
  {
    var sensor = EnumerateSensors(gpu)
        .Where(s => s.SensorType == SensorType.Temperature && IsValidTemperature(s.Value))
        .FirstOrDefault(s =>
            s.Name.Contains("Memory", StringComparison.OrdinalIgnoreCase) ||
            s.Name.Contains("VRAM", StringComparison.OrdinalIgnoreCase));
    return sensor?.Value;
  }

  private static double? ReadGpuFanRpm(IHardware gpu)
  {
    var fans = EnumerateSensors(gpu)
        .Where(s => s.SensorType == SensorType.Fan && s.Value is > 0)
        .Select(s => (double)s.Value!.Value)
        .ToList();

    return fans.Count > 0 ? fans.Max() : null;
  }

  private double? ReadOverallFanRpm(IReadOnlyList<GpuReading> gpuReadings)
  {
    var fans = new List<double>();

    if (_cpu is not null)
    {
      fans.AddRange(EnumerateSensors(_cpu)
          .Where(s => s.SensorType == SensorType.Fan && s.Value is > 0)
          .Select(s => (double)s.Value!.Value));
    }

    foreach (var hardware in _extraHardware)
    {
      fans.AddRange(EnumerateSensors(hardware)
          .Where(s => s.SensorType == SensorType.Fan && s.Value is > 0)
          .Select(s => (double)s.Value!.Value));
    }

    foreach (var gpu in gpuReadings)
    {
      if (gpu.FanRpm is { } rpm)
      {
        fans.Add(rpm);
      }
    }

    return fans.Count > 0 ? fans.Max() : null;
  }

  private static IEnumerable<ISensor> EnumerateSensors(IHardware hardware)
  {
    foreach (var sensor in hardware.Sensors)
    {
      yield return sensor;
    }

    foreach (var subHardware in hardware.SubHardware)
    {
      foreach (var sensor in EnumerateSensors(subHardware))
      {
        yield return sensor;
      }
    }
  }

  private static int TemperatureScore(string name)
  {
    if (name.Contains("Package", StringComparison.OrdinalIgnoreCase))
    {
      return 100;
    }

    if (name.Contains("Tctl", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Tdie", StringComparison.OrdinalIgnoreCase))
    {
      return 95;
    }

    if (name.Contains("Core Max", StringComparison.OrdinalIgnoreCase))
    {
      return 90;
    }

    if (name.Contains("Core Average", StringComparison.OrdinalIgnoreCase))
    {
      return 85;
    }

    if (name.Contains("CPU", StringComparison.OrdinalIgnoreCase))
    {
      return 80;
    }

    return 10;
  }

  private string BuildStatus(double? cpuTemp, IReadOnlyList<GpuReading> gpuReadings)
  {
    if (_cpu is null && gpuReadings.Count == 0)
    {
      return "No hardware sensors detected.";
    }

    var lines = new List<string>();

    if (_cpu is not null)
    {
      lines.Add(cpuTemp.HasValue
          ? $"CPU  {_cpu.Name} · temperature available"
          : $"CPU  {_cpu.Name} · temperature unavailable");
    }

    foreach (var gpu in gpuReadings)
    {
      lines.Add(gpu.TempC.HasValue || gpu.UsagePercent.HasValue
          ? $"GPU  {gpu.Name} · sensors available"
          : $"GPU  {gpu.Name} · sensors unavailable");
    }

    return string.Join(Environment.NewLine, lines);
  }

  private void CloseComputer()
  {
    try
    {
      _computer?.Close();
    }
    catch (Exception)
    {
      // Best effort: the computer reference is dropped below regardless.
    }

    _computer = null;
    _cpu = null;
    _gpus.Clear();
    _extraHardware.Clear();
    _primaryGpu = null;
    _opened = false;
  }

  public void Dispose()
  {
    lock (_gate)
    {
      if (_disposed)
      {
        return;
      }

      _disposed = true;
      CloseComputer();
    }
  }

  private sealed record GpuReading(
      IHardware Hardware,
      string Name,
      double? UsagePercent,
      double? TempC,
      bool IsIntegrated,
      double? ClockMhz,
      double? VramUsedMb,
      double? VramTotalMb,
      double? FanRpm,
      double? VramTempC);
}

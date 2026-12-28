using SystemMonitor.Models;

namespace SystemMonitor.Services;

public sealed class MonitorService : IDisposable
{
  private readonly CpuUsageReader _cpu = new();
  private readonly HardwareMonitorService _hardware = new();
  private readonly FpsMonitor _fps = new();
  private readonly Timer _timer;

  private int _updateIntervalMs = 1000;
  private int _tickInProgress;
  private volatile bool _started;
  private volatile bool _disposed;

  public MonitorService()
  {
    _timer = new Timer(Tick, null, Timeout.Infinite, Timeout.Infinite);
  }

  public event EventHandler<SystemSnapshot>? SnapshotUpdated;

  public bool IsElevated { get; } = ElevationHelper.IsElevated();

  public void SetDataMonitor(string? deviceName) => _fps.SetTargetMonitor(deviceName);

  /// <summary>
  /// Closes the hardware monitor and clears cached diagnostics so the next
  /// tick re-opens and re-enumerates sensors. When <paramref name="holdClosedFor"/>
  /// is positive, reopening is deferred for that long while the last known
  /// capabilities are kept so rows stay visible.
  /// </summary>
  public void RefreshHardware(TimeSpan? holdClosedFor = null) => _hardware.Reset(holdClosedFor);

  /// <summary>
  /// Sets the polling interval, clamped to 200–2000 ms. An unchanged
  /// value leaves the timer alone; when running, a changed value applies
  /// as the new period on the next tick (no immediate tick is fired).
  /// </summary>
  public void SetUpdateInterval(int milliseconds)
  {
    var clamped = Math.Clamp(
        milliseconds, AppSettings.MinUpdateIntervalMs, AppSettings.MaxUpdateIntervalMs);

    if (clamped == _updateIntervalMs)
    {
      return;
    }

    _updateIntervalMs = clamped;

    if (_started)
    {
      _timer.Change(clamped, clamped);
    }
  }

  public void Start()
  {
    if (_started || _disposed)
    {
      return;
    }

    _started = true;
    _fps.Start();
    _timer.Change(0, _updateIntervalMs);
  }

  public void Stop()
  {
    if (!_started)
    {
      return;
    }

    _started = false;
    _timer.Change(Timeout.Infinite, Timeout.Infinite);
  }

  private void Tick(object? state)
  {
    if (_disposed || Interlocked.Exchange(ref _tickInProgress, 1) == 1)
    {
      return;
    }

    try
    {
      if (_disposed)
      {
        return;
      }

      var cpuUsage = _cpu.GetUsagePercent();
      var memory = MemoryReader.Read();
      var hardware = _hardware.Read();
      var fps = _fps.GetStats();
      var specs = SystemSpecsService.Read();

      var snapshot = new SystemSnapshot
      {
        CpuUsagePercent = cpuUsage,
        CpuTempC = hardware.CpuTempC,
        CpuClockMhz = hardware.CpuClockMhz,
        CpuName = hardware.CpuName,
        GpuUsagePercent = hardware.GpuUsagePercent,
        GpuTempC = hardware.GpuTempC,
        GpuClockMhz = hardware.GpuClockMhz,
        GpuVramUsedMb = hardware.GpuVramUsedMb,
        GpuVramTotalMb = hardware.GpuVramTotalMb,
        GpuVramTempC = hardware.GpuVramTempC,
        GpuFanRpm = hardware.GpuFanRpm,
        GpuPowerW = hardware.GpuPowerW,
        GpuName = hardware.GpuName,
        GpuIsIntegrated = hardware.GpuIsIntegrated,
        FanRpm = hardware.FanRpm,
        Gpus = hardware.Gpus ?? Array.Empty<GpuStats>(),
        AvailableOverlayItems = hardware.AvailableItems,
        RamUsedGb = memory.UsedGb,
        RamTotalGb = memory.TotalGb,
        RamSpeedMhz = memory.SpeedMhz,
        OsName = specs.OsName,
        SystemModel = specs.SystemModel,
        BaseBoard = specs.BaseBoard,
        BiosVersion = specs.BiosVersion,
        FpsCurrent = fps.Current,
        FpsAverage = fps.Average,
        FpsOnePercentLow = fps.OnePercentLow,
        FpsFrameTimeMs = fps.FrameTimeMs,
        FpsPointOnePercentLow = fps.PointOnePercentLow,
        FpsProcessName = fps.ProcessName,
        HardwareStatus = hardware.Status,
        HardwareDiagnostics = hardware.Diagnostics,
        FpsStatus = _fps.Status
      };

      if (!_disposed)
      {
        SnapshotUpdated?.Invoke(this, snapshot);
      }
    }
    catch (Exception)
    {
      // Keep the previous values and try again on the next tick.
    }
    finally
    {
      Interlocked.Exchange(ref _tickInProgress, 0);
    }
  }

  public void Dispose()
  {
    if (_disposed)
    {
      return;
    }

    _disposed = true;
    Stop();

    // Quiesce the timer before touching the sources a tick may still be
    // reading from. Dispose(WaitHandle) stops new callbacks and signals
    // when in-flight ones finish; wait only briefly here (this runs on
    // the UI thread at exit) and finish the teardown in the background
    // if a tick is stuck in a slow sensor/WMI read.
    var tickComplete = new ManualResetEvent(initialState: false);
    _timer.Dispose(tickComplete);

    if (tickComplete.WaitOne(TimeSpan.FromMilliseconds(500)))
    {
      _fps.Dispose();
      _hardware.Dispose();
      tickComplete.Dispose();
      return;
    }

    var fps = _fps;
    var hardware = _hardware;
    _ = Task.Run(() =>
    {
      try
      {
        tickComplete.WaitOne(TimeSpan.FromSeconds(5));
        fps.Dispose();
        hardware.Dispose();
      }
      finally
      {
        tickComplete.Dispose();
      }
    });
  }
}

public static class ElevationHelper
{
  public static bool IsElevated()
  {
    try
    {
      using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
      var principal = new System.Security.Principal.WindowsPrincipal(identity);
      return principal.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
    }
    catch
    {
      return false;
    }
  }
}

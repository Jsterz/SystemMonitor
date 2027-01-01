using System.Diagnostics;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;
using SystemMonitor.Interop;
using SystemMonitor.Models;
using Forms = System.Windows.Forms;

namespace SystemMonitor.Services;

/// <summary>
/// Captures present events from the DXGI and D3D9 ETW providers and turns them
/// into current FPS, average FPS and a 1% low. This is the same user-mode event
/// source that PresentMon uses for application frame timing.
/// </summary>
public sealed class FpsMonitor : IDisposable
{
  private static readonly Guid DxgiProvider = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");
  private static readonly Guid D3d9Provider = new("783ACA0A-790E-4D7F-8451-AA850511C6B9");

  private const int DxgiPresentStart = 42;
  private const int DxgiPresentMultiplaneOverlayStart = 55;
  private const int D3d9PresentStart = 1;
  private const ulong DxgiPresentKeyword = 0x8000000000000002UL;

  private const double HistorySeconds = 60.0;
  private const double RecentSeconds = 2.0;
  private const double AverageSeconds = 10.0;
  private const double CurrentSeconds = 1.0;

  private readonly object _gate = new();
  private readonly Dictionary<int, ProcessPresents> _processes = new();
  private readonly Dictionary<int, string> _processNames = new();
  private readonly int _ownProcessId = Environment.ProcessId;

  private volatile string _targetMonitorDeviceName = string.Empty;

  private TraceEventSession? _session;
  private Thread? _pumpThread;
  private DateTime _lastCleanupUtc = DateTime.MinValue;
  private volatile string _status = "Starting FPS capture…";
  private volatile bool _disposed;

  public string Status => _status;

  public bool IsRunning => _pumpThread is { IsAlive: true };

  /// <summary>
  /// Restricts FPS measurement to a display. Pass an empty value to follow the
  /// foreground or most recently presenting application.
  /// </summary>
  public void SetTargetMonitor(string? deviceName)
  {
    var normalized = deviceName ?? string.Empty;

    if (string.Equals(_targetMonitorDeviceName, normalized, StringComparison.OrdinalIgnoreCase))
    {
      return;
    }

    _targetMonitorDeviceName = normalized;
  }

  public void Start()
  {
    if (_session is not null || _disposed)
    {
      return;
    }

    TraceEventSession? session = null;

    try
    {
      // The default constructor replaces an orphaned session with the same name.
      session = new TraceEventSession("SystemMonitor-FPS");
      session.EnableProvider(DxgiProvider, TraceEventLevel.Verbose, DxgiPresentKeyword);
      session.EnableProvider(D3d9Provider, TraceEventLevel.Verbose, DxgiPresentKeyword);
      session.Source.Dynamic.All += OnTraceEvent;

      _session = session;
      _pumpThread = new Thread(() => PumpEvents(session))
      {
        IsBackground = true,
        Name = "SystemMonitor FPS ETW pump"
      };
      _pumpThread.Start();

      _status = "Capturing DXGI / D3D9 present events.";
    }
    catch (UnauthorizedAccessException)
    {
      _status = "FPS capture needs administrator rights. Restart System Monitor as administrator.";

      try
      {
        session?.Dispose();
      }
      catch
      {
        // Ignore.
      }

      session = null;
      _pumpThread = null;
      _session = null;
    }
    catch (Exception ex)
    {
      _status = "FPS capture unavailable: " + ex.Message;

      try
      {
        session?.Dispose();
      }
      catch
      {
        // Ignore.
      }

      session = null;
      _pumpThread = null;
      _session = null;
    }
  }

  public FpsStats GetStats()
  {
    var nowTick = Environment.TickCount64;
    PresentSample[] samples;
    int targetPid;
    string? processName;

    // Snapshot under the lock, then release it: the FPS math (including a
    // sort of up to a minute of frame times for the 1% low) and the
    // process-name lookup below must not block the ETW pump thread,
    // which takes the same gate for every present event.
    lock (_gate)
    {
      Cleanup(nowTick);

      var recent = _processes
          .Where(kv => nowTick - kv.Value.LastArrivalTick <= (long)(RecentSeconds * 1000))
          .ToList();

      if (recent.Count == 0)
      {
        return FpsStats.Empty;
      }

      targetPid = FindTargetProcess(recent, nowTick);

      if (!_processes.TryGetValue(targetPid, out var process) || process.Swapchains.Count == 0)
      {
        return FpsStats.Empty;
      }

      var activeSwapchain = process.Swapchains
          .OrderByDescending(kv => CountRecent(kv.Value, nowTick, RecentSeconds))
          .First();

      if (activeSwapchain.Value.Count == 0)
      {
        return FpsStats.Empty;
      }

      samples = activeSwapchain.Value.ToArray();
      processName = _processNames.TryGetValue(targetPid, out var cached) ? cached : null;
    }

    var current = ComputeFps(samples, nowTick, CurrentSeconds);
    var average = ComputeFps(samples, nowTick, AverageSeconds);
    var onePercentLow = ComputeOnePercentLow(samples, nowTick, HistorySeconds);
    var frameTimeMs = ComputeFrameTimeMs(samples, nowTick, CurrentSeconds);
    var pointOnePercentLow = ComputePointOnePercentLow(samples, nowTick, HistorySeconds);

    if (processName is null)
    {
      processName = GetProcessName(targetPid);

      lock (_gate)
      {
        if (!_disposed && !_processNames.ContainsKey(targetPid))
        {
          _processNames[targetPid] = processName;
        }
      }
    }

    return new FpsStats(
        current,
        average,
        onePercentLow,
        processName,
        frameTimeMs,
        pointOnePercentLow);
  }

  private int FindTargetProcess(List<KeyValuePair<int, ProcessPresents>> recent, long nowTick)
  {
    var monitor = _targetMonitorDeviceName;

    if (!string.IsNullOrWhiteSpace(monitor))
    {
      foreach (var candidate in recent.OrderByDescending(kv => kv.Value.CountRecent(nowTick, RecentSeconds)))
      {
        if (IsProcessOnMonitor(candidate.Key, monitor))
        {
          return candidate.Key;
        }
      }
    }

    var foregroundPid = GetForegroundProcessId();
    return recent.Any(kv => kv.Key == foregroundPid)
        ? foregroundPid
        : recent
            .OrderByDescending(kv => kv.Value.CountRecent(nowTick, RecentSeconds))
            .First()
            .Key;
  }

  private static bool IsProcessOnMonitor(int processId, string deviceName)
  {
    try
    {
      var found = false;

      NativeMethods.EnumWindows((handle, _) =>
      {
        try
        {
          NativeMethods.GetWindowThreadProcessId(handle, out var windowProcessId);

          if (windowProcessId != unchecked((uint)processId) || !NativeMethods.IsWindowVisible(handle))
          {
            return true;
          }

          var screen = Forms.Screen.FromHandle(handle);
          if (string.Equals(screen.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase))
          {
            found = true;
            return false;
          }
        }
        catch
        {
          // Ignore windows that disappear while enumerating.
        }

        return true;
      }, IntPtr.Zero);

      return found;
    }
    catch
    {
      return false;
    }
  }

  private void PumpEvents(TraceEventSession session)
  {
    try
    {
      session.Source.Process();

      if (!_disposed)
      {
        _status = "FPS capture stopped.";
      }
    }
    catch (Exception ex)
    {
      if (!_disposed)
      {
        _status = "FPS capture error: " + ex.Message;
      }
    }
  }

  private void OnTraceEvent(TraceEvent data)
  {
    if (_disposed)
    {
      return;
    }

    try
    {
      var processId = data.ProcessID;
      if (processId <= 0 || processId == _ownProcessId)
      {
        return;
      }

      var provider = data.ProviderGuid;
      ulong swapchain = 0;
      var isPresent = false;

      if (provider == DxgiProvider &&
          ((int)data.ID == DxgiPresentStart || (int)data.ID == DxgiPresentMultiplaneOverlayStart))
      {
        // DXGI_PRESENT_TEST frames are not real presents.
        if ((ReadUInt32(data, "Flags") & 1u) != 0)
        {
          return;
        }

        swapchain = ReadUInt64(data, "pIDXGISwapChain");
        isPresent = true;
      }
      else if (provider == D3d9Provider && (int)data.ID == D3d9PresentStart)
      {
        swapchain = ReadUInt64(data, "pSwapchain");
        isPresent = true;
      }

      if (!isPresent)
      {
        return;
      }

      var sample = new PresentSample(data.TimeStampRelativeMSec, Environment.TickCount64);
      var nowTick = sample.ArrivalTick;

      var needsProcessName = false;

      lock (_gate)
      {
        if (!_processes.TryGetValue(processId, out var process))
        {
          process = new ProcessPresents();
          _processes[processId] = process;
        }

        if (!process.Swapchains.TryGetValue(swapchain, out var queue))
        {
          queue = new Queue<PresentSample>();
          process.Swapchains[swapchain] = queue;
        }

        queue.Enqueue(sample);
        TrimQueue(queue, nowTick);

        process.LastArrivalTick = nowTick;

        needsProcessName = !_processNames.ContainsKey(processId);
      }

      // Process.GetProcessById can be slow; never do it holding the gate
      // the pump needs for the next present event.
      if (needsProcessName && !_disposed)
      {
        var processName = GetProcessName(processId);

        lock (_gate)
        {
          if (!_processNames.ContainsKey(processId))
          {
            _processNames[processId] = processName;
          }
        }
      }
    }
    catch
    {
      // A malformed event should never stop the capture thread.
    }
  }

  private void Cleanup(long nowTick)
  {
    if ((DateTime.UtcNow - _lastCleanupUtc).TotalSeconds < 5)
    {
      return;
    }

    _lastCleanupUtc = DateTime.UtcNow;

    var expired = _processes
        .Where(kv => nowTick - kv.Value.LastArrivalTick > (long)(HistorySeconds * 1000) + 5000)
        .Select(kv => kv.Key)
        .ToList();

    foreach (var processId in expired)
    {
      _processes.Remove(processId);
      _processNames.Remove(processId);
    }

    foreach (var process in _processes.Values)
    {
      var emptySwapchains = process.Swapchains
          .Where(kv => kv.Value.Count == 0)
          .Select(kv => kv.Key)
          .ToList();

      foreach (var swapchain in emptySwapchains)
      {
        process.Swapchains.Remove(swapchain);
      }
    }
  }

  private static void TrimQueue(Queue<PresentSample> queue, long nowTick)
  {
    var cutoff = nowTick - (long)(HistorySeconds * 1000);
    while (queue.Count > 0 && queue.Peek().ArrivalTick < cutoff)
    {
      queue.Dequeue();
    }
  }

  private static int CountRecent(Queue<PresentSample> samples, long nowTick, double seconds)
  {
    var cutoff = nowTick - (long)(seconds * 1000);
    return samples.Count(sample => sample.ArrivalTick >= cutoff);
  }

  internal static double? ComputeFps(IReadOnlyList<PresentSample> samples, long nowTick, double seconds)
  {
    var cutoff = nowTick - (long)(seconds * 1000);
    var recent = samples.Where(sample => sample.ArrivalTick >= cutoff).ToList();

    if (recent.Count < 2)
    {
      return null;
    }

    var first = recent[0].TimeMs;
    var last = recent[^1].TimeMs;
    var elapsed = last - first;

    if (elapsed <= 0)
    {
      return null;
    }

    return (recent.Count - 1) * 1000.0 / elapsed;
  }

  internal static double? ComputeOnePercentLow(IReadOnlyList<PresentSample> samples, long nowTick, double seconds)
  {
    var cutoff = nowTick - (long)(seconds * 1000);
    var recent = samples.Where(sample => sample.ArrivalTick >= cutoff).ToList();

    if (recent.Count < 120)
    {
      // Not enough frames yet for a meaningful 1% low.
      return null;
    }

    var frameTimes = new List<double>(recent.Count - 1);
    for (var i = 1; i < recent.Count; i++)
    {
      var frameTime = recent[i].TimeMs - recent[i - 1].TimeMs;
      if (frameTime > 0)
      {
        frameTimes.Add(frameTime);
      }
    }

    if (frameTimes.Count < 100)
    {
      return null;
    }

    frameTimes.Sort(static (a, b) => b.CompareTo(a));

    var worstCount = Math.Max(1, (int)Math.Ceiling(frameTimes.Count * 0.01));
    var worstAverage = 0.0;

    for (var i = 0; i < worstCount; i++)
    {
      worstAverage += frameTimes[i];
    }

    worstAverage /= worstCount;

    if (worstAverage <= 0)
    {
      return null;
    }

    return 1000.0 / worstAverage;
  }

  internal static double? ComputeFrameTimeMs(IReadOnlyList<PresentSample> samples, long nowTick, double seconds)
  {
    var cutoff = nowTick - (long)(seconds * 1000);
    var recent = samples.Where(sample => sample.ArrivalTick >= cutoff).ToList();

    if (recent.Count < 2)
    {
      return null;
    }

    var elapsed = recent[^1].TimeMs - recent[0].TimeMs;

    if (elapsed <= 0)
    {
      return null;
    }

    return elapsed / (recent.Count - 1);
  }

  internal static double? ComputePointOnePercentLow(IReadOnlyList<PresentSample> samples, long nowTick, double seconds)
  {
    var cutoff = nowTick - (long)(seconds * 1000);
    var recent = samples.Where(sample => sample.ArrivalTick >= cutoff).ToList();

    var frameTimes = new List<double>(Math.Max(0, recent.Count - 1));
    for (var i = 1; i < recent.Count; i++)
    {
      var frameTime = recent[i].TimeMs - recent[i - 1].TimeMs;
      if (frameTime > 0)
      {
        frameTimes.Add(frameTime);
      }
    }

    if (frameTimes.Count < 1000)
    {
      return null;
    }

    frameTimes.Sort(static (a, b) => b.CompareTo(a));

    var worstCount = Math.Max(1, (int)Math.Ceiling(frameTimes.Count * 0.001));
    var worstAverage = 0.0;

    for (var i = 0; i < worstCount; i++)
    {
      worstAverage += frameTimes[i];
    }

    worstAverage /= worstCount;

    if (worstAverage <= 0)
    {
      return null;
    }

    return 1000.0 / worstAverage;
  }

  private static uint ReadUInt32(TraceEvent data, string name)
  {
    try
    {
      return data.PayloadByName(name) switch
      {
        uint value => value,
        int value => unchecked((uint)value),
        ulong value => unchecked((uint)value),
        long value => unchecked((uint)value),
        ushort value => value,
        _ => 0
      };
    }
    catch
    {
      return 0;
    }
  }

  private static ulong ReadUInt64(TraceEvent data, string name)
  {
    try
    {
      return data.PayloadByName(name) switch
      {
        ulong value => value,
        long value => unchecked((ulong)value),
        uint value => value,
        int value => unchecked((uint)value),
        _ => 0
      };
    }
    catch
    {
      return 0;
    }
  }

  private static int GetForegroundProcessId()
  {
    var window = NativeMethods.GetForegroundWindow();
    if (window == IntPtr.Zero)
    {
      return 0;
    }

    NativeMethods.GetWindowThreadProcessId(window, out var processId);
    return unchecked((int)processId);
  }

  private static string GetProcessName(int processId)
  {
    try
    {
      using var process = Process.GetProcessById(processId);
      return process.ProcessName;
    }
    catch
    {
      return $"PID {processId}";
    }
  }

  public void Dispose()
  {
    if (_disposed)
    {
      return;
    }

    _disposed = true;

    // Detach synchronously so no new work starts, but stop/dispose/join
    // in the background: stopping the session blocks until the pump
    // thread drains, and Dispose typically runs on the UI thread at exit.
    var session = _session;
    var pumpThread = _pumpThread;
    _session = null;
    _pumpThread = null;

    lock (_gate)
    {
      _processes.Clear();
      _processNames.Clear();
    }

    if (session is null && pumpThread is null)
    {
      return;
    }

    _ = Task.Run(() =>
    {
      try
      {
        session?.Stop();
      }
      catch (Exception)
      {
        // Best effort during shutdown.
      }

      try
      {
        session?.Dispose();
      }
      catch (Exception)
      {
        // Best effort during shutdown.
      }

      try
      {
        pumpThread?.Join(2000);
      }
      catch (Exception)
      {
        // Best effort during shutdown.
      }
    });
  }

  private sealed class ProcessPresents
  {
    public Dictionary<ulong, Queue<PresentSample>> Swapchains { get; } = new();

    public long LastArrivalTick { get; set; }

    public int CountRecent(long nowTick, double seconds)
    {
      var cutoff = nowTick - (long)(seconds * 1000);
      return Swapchains.Values.Sum(queue => queue.Count(sample => sample.ArrivalTick >= cutoff));
    }
  }

  internal readonly record struct PresentSample(double TimeMs, long ArrivalTick);
}

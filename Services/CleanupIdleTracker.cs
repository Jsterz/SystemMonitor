using System.Diagnostics;
using System.Text.Json;

namespace SystemMonitor.Services;

/// <summary>
/// Tracks per-process last-activity timestamps from periodic samples and persists
/// observed idle durations to disk. Idle time is only ever counted from observations
/// made while the tracker was running; process start time is never used as a fallback.
/// </summary>
public sealed class CleanupIdleTracker
{
  /// <summary>Interval between periodic activity samples.</summary>
  public static readonly TimeSpan SampleInterval = TimeSpan.FromSeconds(30);

  /// <summary>CPU time delta in one sample above which a process counts as active.</summary>
  public static readonly TimeSpan ActivityCpuThreshold = TimeSpan.FromMilliseconds(10);

  /// <summary>I/O byte delta in one sample above which a process counts as active.</summary>
  public const long ActivityIoThresholdBytes = 4096;

  private static readonly TimeSpan StartTimeTolerance = TimeSpan.FromSeconds(1);
  private static readonly TimeSpan MaxEntryAge = TimeSpan.FromDays(30);
  private static readonly TimeSpan FirstSampleDelay = TimeSpan.FromSeconds(1);

  private static readonly JsonSerializerOptions JsonOptions = new()
  {
    WriteIndented = true,
    PropertyNameCaseInsensitive = true
  };

  private readonly object _gate = new();
  private readonly string _stateFilePath;
  private readonly List<Entry> _entries = new();
  private bool _loaded;
  private bool _used;
  private bool _stopped;
  private System.Threading.Timer? _timer;

  /// <summary>Default state file: <c>cleanup-idle.json</c> in the runtime folder.</summary>
  internal static readonly string DefaultStateFilePath =
      RuntimeFolder.GetFilePath("cleanup-idle.json");

  private static readonly string LegacyStateFilePath = Path.Combine(
      Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
      "SystemMonitor",
      "cleanup-idle.json");

  /// <summary>
  /// Shared tracker persisted as <c>cleanup-idle.json</c> in the runtime
  /// folder (see <see cref="RuntimeFolder"/>), created and used there only.
  /// A state file left in the previous per-user location is moved here on
  /// first load (see EnsureLoadedLocked).
  /// </summary>
  public static CleanupIdleTracker Instance { get; } = new(DefaultStateFilePath);

  /// <summary>Creates a tracker backed by <paramref name="stateFilePath"/>; no I/O happens until first use.</summary>
  public CleanupIdleTracker(string stateFilePath)
  {
    if (string.IsNullOrWhiteSpace(stateFilePath))
    {
      throw new ArgumentException("A state file path is required.", nameof(stateFilePath));
    }

    _stateFilePath = stateFilePath;
  }

  /// <summary>Starts the periodic sampling timer (first sample after 1 s, then every <see cref="SampleInterval"/>).</summary>
  public void Start()
  {
    lock (_gate)
    {
      if (_timer is not null)
      {
        return;
      }

      _stopped = false;
      _used = true;
      _timer = new System.Threading.Timer(OnTimerTick, null, FirstSampleDelay, SampleInterval);
    }
  }

  /// <summary>
  /// Stops the sampling timer, waits for any in-flight sample to finish, and persists
  /// the current state best effort.
  /// </summary>
  public void Stop()
  {
    System.Threading.Timer? timer;
    lock (_gate)
    {
      // A tracker that was never started and never observed anything must not
      // read or write the shared state file: secondary/early-failed instances
      // run Stop() during shutdown and would otherwise race the primary's saves.
      if (!_used)
      {
        return;
      }

      _stopped = true;
      timer = _timer;
      _timer = null;
    }

    if (timer is not null)
    {
      try
      {
        using var completed = new ManualResetEvent(false);
        if (timer.Dispose(completed))
        {
          completed.WaitOne();
        }
      }
      catch
      {
        // Ignore timer disposal failures.
      }
    }

    lock (_gate)
    {
      var now = DateTime.UtcNow;
      EnsureLoadedLocked(now);
      SaveLocked(now);
    }
  }

  /// <summary>
  /// Records an observation for a process identity. A first sighting starts the idle
  /// timer at <paramref name="nowUtc"/>; active observations advance the last-active time.
  /// </summary>
  internal void ObserveProcess(int processId, DateTime startTimeUtc, bool active, DateTime nowUtc)
  {
    lock (_gate)
    {
      ObserveProcessLocked(processId, NormalizeUtc(startTimeUtc), active, NormalizeUtc(nowUtc));
    }
  }

  /// <summary>
  /// Returns the observed idle duration for a process identity, or null when the identity
  /// has never been observed. The result is never negative.
  /// </summary>
  internal TimeSpan? GetIdleDuration(int processId, DateTime startTimeUtc, DateTime nowUtc)
  {
    lock (_gate)
    {
      var start = NormalizeUtc(startTimeUtc);
      var now = NormalizeUtc(nowUtc);
      EnsureLoadedLocked(now);

      var entry = FindEntryLocked(processId, start);
      if (entry is null)
      {
        return null;
      }

      var idle = now - entry.LastActiveUtc;
      return idle < TimeSpan.Zero ? TimeSpan.Zero : idle;
    }
  }

  /// <summary>
  /// Takes one activity sample over all live processes, updates the tracked state, and
  /// persists it best effort. Never throws.
  /// </summary>
  internal void SampleOnce(DateTime nowUtc)
  {
    try
    {
      var now = NormalizeUtc(nowUtc);
      var gui = CleanupProcessPolicy.GetGuiWindowSnapshot();
      var audio = AudioSessionReader.GetProcessesWithActiveAudio();

      Process[] processes;
      try
      {
        processes = Process.GetProcesses();
      }
      catch
      {
        return;
      }

      var samples = new List<ProcessSample>(processes.Length);
      var livePids = new HashSet<int>();

      try
      {
        foreach (var process in processes)
        {
          try
          {
            int processId;
            try
            {
              processId = process.Id;
            }
            catch
            {
              continue;
            }

            livePids.Add(processId);

            DateTime startTimeUtc;
            double cpuMs;
            try
            {
              startTimeUtc = NormalizeUtc(process.StartTime.ToUniversalTime());
              cpuMs = process.TotalProcessorTime.TotalMilliseconds;
            }
            catch
            {
              continue;
            }

            long? ioBytes = CleanupProcessPolicy.TryReadIoBytes(process);
            bool onScreen = gui is not null && gui.OnScreenProcessIds.Contains(processId);
            bool hasAudio = audio.Contains(processId);
            samples.Add(new ProcessSample(processId, startTimeUtc, cpuMs, ioBytes, onScreen, hasAudio));
          }
          catch
          {
            // Skip processes that fail to inspect.
          }
        }
      }
      finally
      {
        foreach (var process in processes)
        {
          try
          {
            process.Dispose();
          }
          catch
          {
            // Ignore dispose failures.
          }
        }
      }

      lock (_gate)
      {
        EnsureLoadedLocked(now);

        foreach (var sample in samples)
        {
          var existing = FindEntryLocked(sample.ProcessId, sample.StartTimeUtc);
          double cpuDeltaMs = 0;
          long ioDeltaBytes = 0;

          if (existing is not null)
          {
            if (existing.PreviousCpuMs.HasValue)
            {
              cpuDeltaMs = Math.Max(0, sample.CpuMs - existing.PreviousCpuMs.Value);
            }

            if (existing.PreviousIoBytes.HasValue && sample.IoBytes.HasValue)
            {
              ioDeltaBytes = Math.Max(0, sample.IoBytes.Value - existing.PreviousIoBytes.Value);
            }
          }

          bool active = sample.OnScreenGui
              || sample.HasActiveAudio
              || cpuDeltaMs > ActivityCpuThreshold.TotalMilliseconds
              || ioDeltaBytes > ActivityIoThresholdBytes;

          var entry = ObserveProcessLocked(sample.ProcessId, sample.StartTimeUtc, active, now);
          entry.PreviousCpuMs = sample.CpuMs;
          if (sample.IoBytes.HasValue)
          {
            entry.PreviousIoBytes = sample.IoBytes.Value;
          }
        }

        SaveLocked(now, livePids);
      }
    }
    catch
    {
      // Sampling is best effort and must never throw.
    }
  }

  private void OnTimerTick(object? state)
  {
    lock (_gate)
    {
      if (_stopped)
      {
        return;
      }
    }

    try
    {
      SampleOnce(DateTime.UtcNow);
    }
    catch
    {
      // Never let timer callbacks throw.
    }
  }

  private Entry ObserveProcessLocked(int processId, DateTime startTimeUtc, bool active, DateTime nowUtc)
  {
    EnsureLoadedLocked(nowUtc);

    var entry = FindEntryLocked(processId, startTimeUtc);
    if (entry is null)
    {
      entry = new Entry
      {
        ProcessId = processId,
        StartTimeUtc = startTimeUtc,
        LastActiveUtc = nowUtc,
        LastSeenUtc = nowUtc
      };
      _entries.Add(entry);
      return entry;
    }

    if (nowUtc > entry.LastSeenUtc)
    {
      entry.LastSeenUtc = nowUtc;
    }

    if (active && nowUtc > entry.LastActiveUtc)
    {
      entry.LastActiveUtc = nowUtc;
    }

    return entry;
  }

  private Entry? FindEntryLocked(int processId, DateTime startTimeUtc)
  {
    foreach (var entry in _entries)
    {
      if (entry.ProcessId == processId &&
          (entry.StartTimeUtc - startTimeUtc).Duration() <= StartTimeTolerance)
      {
        return entry;
      }
    }

    return null;
  }

  /// <summary>
  /// Moves a state file left in the previous per-user location into the
  /// runtime folder, once. Only the shared default path migrates — a
  /// redirected path (tests) never touches the real legacy file — and an
  /// existing runtime file is never overwritten. Best effort: a failed
  /// move leaves the old file untouched and loading proceeds without it.
  /// </summary>
  private void MigrateLegacyStateFile()
  {
    try
    {
      if (!string.Equals(_stateFilePath, DefaultStateFilePath, StringComparison.OrdinalIgnoreCase) ||
          File.Exists(_stateFilePath) ||
          !File.Exists(LegacyStateFilePath))
      {
        return;
      }

      var directory = Path.GetDirectoryName(_stateFilePath);
      if (!string.IsNullOrEmpty(directory))
      {
        Directory.CreateDirectory(directory);
      }

      File.Move(LegacyStateFilePath, _stateFilePath, overwrite: false);
    }
    catch
    {
      // A failed migration leaves the old file untouched.
    }
  }

  private void EnsureLoadedLocked(DateTime nowUtc)
  {
    if (_loaded)
    {
      return;
    }

    _loaded = true;
    _used = true;

    try
    {
      MigrateLegacyStateFile();

      if (!File.Exists(_stateFilePath))
      {
        return;
      }

      var json = File.ReadAllText(_stateFilePath);
      if (string.IsNullOrWhiteSpace(json))
      {
        return;
      }

      using var document = JsonDocument.Parse(json);
      if (document.RootElement.ValueKind != JsonValueKind.Array)
      {
        return;
      }

      foreach (var element in document.RootElement.EnumerateArray())
      {
        if (element.ValueKind != JsonValueKind.Object)
        {
          continue;
        }

        PersistedEntry? item;
        try
        {
          item = element.Deserialize<PersistedEntry>(JsonOptions);
        }
        catch
        {
          continue;
        }

        if (item is null || item.ProcessId <= 0)
        {
          continue;
        }

        if (item.StartTimeUtc == default || item.LastActiveUtc == default || item.LastSeenUtc == default)
        {
          continue;
        }

        var startTimeUtc = NormalizeUtc(item.StartTimeUtc);
        var lastActiveUtc = NormalizeUtc(item.LastActiveUtc);
        var lastSeenUtc = NormalizeUtc(item.LastSeenUtc);

        if (FindEntryLocked(item.ProcessId, startTimeUtc) is not null)
        {
          continue;
        }

        var observedIdle = lastSeenUtc - lastActiveUtc;
        if (observedIdle < TimeSpan.Zero)
        {
          observedIdle = TimeSpan.Zero;
        }

        if (observedIdle > nowUtc - DateTime.MinValue)
        {
          continue;
        }

        // Only previously observed idle is carried over; downtime while the tracker
        // was not running is discarded by rebasing LastActiveUtc onto nowUtc. LastSeenUtc
        // is also rebased so LastActiveUtc <= LastSeenUtc even if a later save cannot
        // refresh LastSeenUtc (live PID enumeration unavailable).
        _entries.Add(new Entry
        {
          ProcessId = item.ProcessId,
          StartTimeUtc = startTimeUtc,
          LastActiveUtc = nowUtc - observedIdle,
          LastSeenUtc = nowUtc
        });
      }
    }
    catch
    {
      _entries.Clear();
    }
  }

  private void SaveLocked(DateTime nowUtc, HashSet<int>? livePids = null)
  {
    try
    {
      livePids ??= TryGetLiveProcessIds();
      var cutoff = nowUtc - MaxEntryAge;
      var kept = new List<Entry>(_entries.Count);
      var persisted = new List<PersistedEntry>(_entries.Count);

      foreach (var entry in _entries)
      {
        if (livePids is not null && !livePids.Contains(entry.ProcessId))
        {
          continue;
        }

        if (entry.LastActiveUtc < cutoff)
        {
          continue;
        }

        if (livePids is not null && nowUtc > entry.LastSeenUtc)
        {
          entry.LastSeenUtc = nowUtc;
        }

        kept.Add(entry);
        persisted.Add(new PersistedEntry
        {
          ProcessId = entry.ProcessId,
          StartTimeUtc = entry.StartTimeUtc,
          LastActiveUtc = entry.LastActiveUtc,
          LastSeenUtc = entry.LastSeenUtc
        });
      }

      _entries.Clear();
      _entries.AddRange(kept);

      var directory = Path.GetDirectoryName(_stateFilePath);
      if (!string.IsNullOrEmpty(directory))
      {
        Directory.CreateDirectory(directory);
      }

      var json = JsonSerializer.Serialize(persisted, JsonOptions);
      File.WriteAllText(_stateFilePath, json);
    }
    catch
    {
      // Persistence is best effort and must never throw.
    }
  }

  private static HashSet<int>? TryGetLiveProcessIds()
  {
    try
    {
      var pids = new HashSet<int>();
      var processes = Process.GetProcesses();
      foreach (var process in processes)
      {
        try
        {
          pids.Add(process.Id);
        }
        catch
        {
          // Skip processes whose id cannot be read.
        }
        finally
        {
          try
          {
            process.Dispose();
          }
          catch
          {
            // Ignore dispose failures.
          }
        }
      }

      return pids;
    }
    catch
    {
      return null;
    }
  }

  private static DateTime NormalizeUtc(DateTime value) => value.Kind switch
  {
    DateTimeKind.Utc => value,
    DateTimeKind.Local => value.ToUniversalTime(),
    _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
  };

  private readonly record struct ProcessSample(
      int ProcessId,
      DateTime StartTimeUtc,
      double CpuMs,
      long? IoBytes,
      bool OnScreenGui,
      bool HasActiveAudio);

  private sealed class Entry
  {
    public int ProcessId { get; set; }
    public DateTime StartTimeUtc { get; set; }
    public DateTime LastActiveUtc { get; set; }
    public DateTime LastSeenUtc { get; set; }
    public double? PreviousCpuMs { get; set; }
    public long? PreviousIoBytes { get; set; }
  }

  private sealed class PersistedEntry
  {
    public int ProcessId { get; set; }
    public DateTime StartTimeUtc { get; set; }
    public DateTime LastActiveUtc { get; set; }
    public DateTime LastSeenUtc { get; set; }
  }
}

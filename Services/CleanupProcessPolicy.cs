using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using SystemMonitor.Interop;

namespace SystemMonitor.Services;

/// <summary>Shared policy deciding which processes are safe to list for cleanup.</summary>
public static class CleanupProcessPolicy
{
  /// <summary>Minimum age of a process before it can be considered cleanable.</summary>
  public static readonly TimeSpan MinProcessAge = TimeSpan.FromMinutes(10);

  /// <summary>Minimum observed idle duration for a windowless process.</summary>
  public static readonly TimeSpan MinIdleDuration = TimeSpan.FromMinutes(10);

  /// <summary>Minimum observed idle duration for a process with a minimized or hidden window.</summary>
  public static readonly TimeSpan MinWindowIdleDuration = TimeSpan.FromMinutes(15);

  /// <summary>Maximum CPU usage percentage allowed in an idle sample.</summary>
  public const double MaxIdleCpuPercent = 1.0;

  /// <summary>Maximum GPU usage percentage allowed in an idle sample.</summary>
  public const double MaxIdleGpuPercent = 1.0;

  /// <summary>Maximum I/O bytes allowed in an idle sample.</summary>
  public const long MaxIdleIoBytesPerSample = 1024;

  private const uint TH32CS_SNAPPROCESS = 0x2;

  private static readonly HashSet<string> ExcludedProcessNames = new(StringComparer.OrdinalIgnoreCase)
  {
    "System",
    "Idle",
    "Registry",
    "Memory Compression",
    "Secure System",
    "smss",
    "csrss",
    "wininit",
    "winlogon",
    "services",
    "lsass",
    "lsaiso",
    "fontdrvhost",
    "dwm",
    "MsMpEng",
    "SystemMonitor",
    "audiodg",
    "conhost",
    "sihost",
    "explorer",
    "taskhostw",
    "ctfmon",
    "dllhost",
    "RuntimeBroker",
    "SearchHost",
    "SearchApp",
    "ShellExperienceHost",
    "StartMenuExperienceHost",
    "TextInputHost",
    "LockApp",
    "LogonUI",
    "spoolsv",
    "WUDFHost",
    "WUDFCompanionHost",
    "NisSrv",
    "SecurityHealthService",
    "SecurityHealthSystray",
    "backgroundTaskHost",
    "ApplicationFrameHost",
    "Widgets",
    "svchost",
    "WmiPrvSE",
    "dashost",
    "MoUsoCoreWorker",
    "CompPkgSrv",
    "SgrmBroker",
    "nvcontainer",
    "NVDisplay.Container",
    "amdow",
    "RtkAudUService64",
    "igfxEM",
  };

  /// <summary>Snapshot of top-level GUI window ownership by process.</summary>
  internal sealed record GuiWindowSnapshot(
      IReadOnlySet<int> OnScreenProcessIds,
      IReadOnlySet<int> BackgroundWindowProcessIds);

  /// <summary>Returns true when the process name is a protected or system process that must not be touched.</summary>
  internal static bool IsExcludedProcess(string? processName) =>
      !string.IsNullOrEmpty(processName) && ExcludedProcessNames.Contains(processName);

  /// <summary>Returns true when the parent name is a shell or system host that owns unrelated child processes.</summary>
  internal static bool IsShellParentName(string? parentName)
  {
    if (string.IsNullOrWhiteSpace(parentName))
    {
      return false;
    }

    string trimmed = parentName.Trim();
    return trimmed.Equals("explorer", StringComparison.OrdinalIgnoreCase)
        || trimmed.Equals("services", StringComparison.OrdinalIgnoreCase)
        || trimmed.Equals("svchost", StringComparison.OrdinalIgnoreCase);
  }

  /// <summary>
  /// Returns true when the process is a live child of a non-shell parent process that is still running.
  /// </summary>
  internal static bool IsChildProcess(
      int parentProcessId,
      string? parentName,
      IReadOnlySet<int>? runningProcessIds = null)
  {
    if (parentProcessId <= 4 || IsShellParentName(parentName))
    {
      return false;
    }

    if (runningProcessIds is not null && !runningProcessIds.Contains(parentProcessId))
    {
      return false;
    }

    return true;
  }

  /// <summary>
  /// Enumerates all top-level windows and classifies owning processes as on-screen
  /// (visible and not minimized, or foreground) or background (hidden/minimized only).
  /// Returns null when window enumeration fails.
  /// </summary>
  internal static GuiWindowSnapshot? GetGuiWindowSnapshot()
  {
    try
    {
      var onScreen = new HashSet<int>();
      var allWindowPids = new HashSet<int>();

      bool EnumCallback(IntPtr hWnd, IntPtr lParam)
      {
        try
        {
          _ = NativeMethods.GetWindowThreadProcessId(hWnd, out uint pid);
          if (pid <= 4)
          {
            return true;
          }

          int processId = unchecked((int)pid);
          allWindowPids.Add(processId);

          if (NativeMethods.IsWindowVisible(hWnd) && !NativeMethods.IsIconic(hWnd))
          {
            onScreen.Add(processId);
          }
        }
        catch
        {
          // Skip windows that fail to inspect.
        }

        return true;
      }

      if (!NativeMethods.EnumWindows(EnumCallback, IntPtr.Zero))
      {
        return null;
      }

      IntPtr foreground = NativeMethods.GetForegroundWindow();
      if (foreground != IntPtr.Zero)
      {
        _ = NativeMethods.GetWindowThreadProcessId(foreground, out uint foregroundPid);
        if (foregroundPid > 4)
        {
          onScreen.Add(unchecked((int)foregroundPid));
        }
      }

      var background = new HashSet<int>();
      foreach (int pid in allWindowPids)
      {
        if (!onScreen.Contains(pid))
        {
          background.Add(pid);
        }
      }

      return new GuiWindowSnapshot(onScreen, background);
    }
    catch
    {
      return null;
    }
  }

  /// <summary>Returns a map of child process id to parent process id. Empty on failure; never throws.</summary>
  internal static Dictionary<int, int> GetParentProcessIds()
  {
    var result = new Dictionary<int, int>();
    IntPtr snapshot = IntPtr.Zero;
    try
    {
      snapshot = NativeMethods.CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
      if (snapshot == IntPtr.Zero || snapshot == new IntPtr(-1))
      {
        return result;
      }

      var entry = new NativeMethods.PROCESSENTRY32W
      {
        dwSize = (uint)Marshal.SizeOf<NativeMethods.PROCESSENTRY32W>(),
      };

      if (!NativeMethods.Process32FirstW(snapshot, ref entry))
      {
        return result;
      }

      do
      {
        int child = unchecked((int)entry.th32ProcessID);
        int parent = unchecked((int)entry.th32ParentProcessID);
        if (child > 0)
        {
          result[child] = parent;
        }
      }
      while (NativeMethods.Process32NextW(snapshot, ref entry));
    }
    catch
    {
      // Return whatever was collected.
    }
    finally
    {
      if (snapshot != IntPtr.Zero && snapshot != new IntPtr(-1))
      {
        try
        {
          NativeMethods.CloseHandle(snapshot);
        }
        catch
        {
          // Ignore close failures.
        }
      }
    }

    return result;
  }

  /// <summary>
  /// Walks the undirected process tree component containing <paramref name="processId"/>
  /// and reports whether any node has an on-screen GUI, any GUI window, or active audio.
  /// Returns all true when the GUI snapshot is unavailable (fail safe).
  /// </summary>
  internal static (bool HasOnScreenGui, bool HasBackgroundGuiWindow, bool HasActiveAudioSession) GetTreeUsage(
      int processId,
      GuiWindowSnapshot? snapshot,
      IReadOnlySet<int> activeAudioPids,
      IReadOnlyDictionary<int, int> parentByPid)
  {
    if (snapshot is null)
    {
      return (true, true, true);
    }

    var adjacency = new Dictionary<int, List<int>>();
    foreach (var pair in parentByPid)
    {
      int child = pair.Key;
      int parent = pair.Value;
      if (child == parent)
      {
        continue;
      }

      AddNeighbor(adjacency, child, parent);
      AddNeighbor(adjacency, parent, child);
    }

    bool hasOnScreen = false;
    bool hasBackgroundWindow = false;
    bool hasAudio = false;

    var visited = new HashSet<int>();
    var queue = new Queue<int>();
    visited.Add(processId);
    queue.Enqueue(processId);

    while (queue.Count > 0)
    {
      int node = queue.Dequeue();

      if (snapshot.OnScreenProcessIds.Contains(node))
      {
        hasOnScreen = true;
        hasBackgroundWindow = true;
      }
      else if (snapshot.BackgroundWindowProcessIds.Contains(node))
      {
        hasBackgroundWindow = true;
      }

      if (activeAudioPids.Contains(node))
      {
        hasAudio = true;
      }

      if (adjacency.TryGetValue(node, out var neighbors))
      {
        foreach (int neighbor in neighbors)
        {
          if (visited.Add(neighbor))
          {
            queue.Enqueue(neighbor);
          }
        }
      }
    }

    return (hasOnScreen, hasBackgroundWindow, hasAudio);
  }

  private static void AddNeighbor(Dictionary<int, List<int>> adjacency, int from, int to)
  {
    if (!adjacency.TryGetValue(from, out var list))
    {
      list = new List<int>();
      adjacency[from] = list;
    }

    list.Add(to);
  }

  /// <summary>Reads total I/O transfer bytes for a process, or null when unavailable.</summary>
  internal static long? TryReadIoBytes(Process process)
  {
    try
    {
      if (!NativeMethods.GetProcessIoCounters(process.Handle, out var counters))
      {
        return null;
      }

      return unchecked((long)(counters.ReadTransferCount + counters.WriteTransferCount + counters.OtherTransferCount));
    }
    catch
    {
      return null;
    }
  }

  /// <summary>
  /// Returns true only when all activity signals are valid and below the idle thresholds,
  /// the process is old enough, has no on-screen GUI or active audio, and has been observed
  /// idle long enough for its window state.
  /// </summary>
  public static bool IsFullyIdle(
      TimeSpan processAge,
      double gpuUtilizationPercent,
      double cpuUtilizationPercent,
      long ioDeltaBytes,
      bool hasOnScreenGui,
      bool hasBackgroundGuiWindow,
      bool hasActiveAudioSession,
      TimeSpan observedIdleDuration)
  {
    if (processAge < TimeSpan.Zero || observedIdleDuration < TimeSpan.Zero || ioDeltaBytes < 0)
    {
      return false;
    }

    if (!IsValidNonNegative(gpuUtilizationPercent) || !IsValidNonNegative(cpuUtilizationPercent))
    {
      return false;
    }

    if (processAge < MinProcessAge)
    {
      return false;
    }

    if (gpuUtilizationPercent >= MaxIdleGpuPercent || cpuUtilizationPercent >= MaxIdleCpuPercent)
    {
      return false;
    }

    if (ioDeltaBytes > MaxIdleIoBytesPerSample)
    {
      return false;
    }

    if (hasOnScreenGui || hasActiveAudioSession)
    {
      return false;
    }

    TimeSpan requiredIdle = hasBackgroundGuiWindow ? MinWindowIdleDuration : MinIdleDuration;
    return observedIdleDuration >= requiredIdle;
  }

  private static bool IsValidNonNegative(double value) =>
      !double.IsNaN(value) && !double.IsInfinity(value) && value >= 0;

  /// <summary>
  /// Calculates CPU usage percentage across all logical processors for a sample window.
  /// Returns 100 for invalid or non-positive inputs and clamps the result to 0..100.
  /// </summary>
  internal static double CalculateCpuPercent(TimeSpan cpuDelta, TimeSpan window)
  {
    if (window <= TimeSpan.Zero || cpuDelta < TimeSpan.Zero)
    {
      return 100;
    }

    double percent = cpuDelta.TotalMilliseconds / (window.TotalMilliseconds * Environment.ProcessorCount) * 100;
    if (double.IsNaN(percent) || double.IsInfinity(percent))
    {
      return 100;
    }

    return Math.Clamp(percent, 0, 100);
  }

  /// <summary>Returns the process age relative to <paramref name="nowUtc"/>, or zero on failure.</summary>
  internal static TimeSpan GetProcessAge(Process process, DateTime nowUtc)
  {
    try
    {
      return nowUtc - process.StartTime.ToUniversalTime();
    }
    catch
    {
      return TimeSpan.Zero;
    }
  }
}

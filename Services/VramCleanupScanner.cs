using System.Diagnostics;
using System.Globalization;
using SystemMonitor.Models;

namespace SystemMonitor.Services;

/// <summary>Scans running processes and suggests VRAM cleanup actions for idle GPU memory holders.</summary>
public static class VramCleanupScanner
{
  /// <summary>Minimum dedicated GPU memory (512 MB) for a process to be suggested for closing.</summary>
  public const long MinDedicatedBytes = 536_870_912;

  /// <summary>GPU utilization percentage below which a process is considered idle.</summary>
  public const double MaxIdleUtilizationPercent = 1.0;

  /// <summary>Window used to sample per-process GPU utilization.</summary>
  public static readonly TimeSpan UtilizationWindow = TimeSpan.FromSeconds(1);

  /// <summary>Snapshot of a process captured during a scan, used to build VRAM cleanup items.</summary>
  internal sealed record VramCandidate(
      int ProcessId,
      string Name,
      long DedicatedBytes,
      TimeSpan Age,
      TimeSpan IdleDuration,
      double CpuPercent,
      long IoDeltaBytes,
      bool HasOnScreenGui,
      bool HasBackgroundGuiWindow,
      bool HasActiveAudioSession,
      DateTime StartTimeUtc);

  /// <summary>
  /// Builds VRAM cleanup items from sampled candidates and per-process GPU utilization,
  /// keeping only long-idle background processes, sorted by dedicated memory descending.
  /// Entries for the same process id are summed before filtering.
  /// </summary>
  internal static IReadOnlyList<CleanupItem> BuildItems(
      IReadOnlyList<VramCandidate> candidates,
      IReadOnlyDictionary<int, double> utilization,
      int ownProcessId)
  {
    var items = new List<CleanupItem>();
    if (candidates is null || utilization is null)
    {
      return items;
    }

    var totals = new Dictionary<int, long>();
    var byPid = new Dictionary<int, VramCandidate>();
    var order = new List<int>();
    foreach (var candidate in candidates)
    {
      if (candidate is null || candidate.ProcessId <= 0)
      {
        continue;
      }

      if (totals.TryGetValue(candidate.ProcessId, out var existing))
      {
        totals[candidate.ProcessId] = existing + candidate.DedicatedBytes;
      }
      else
      {
        totals[candidate.ProcessId] = candidate.DedicatedBytes;
        byPid[candidate.ProcessId] = candidate;
        order.Add(candidate.ProcessId);
      }
    }

    foreach (int pid in order)
    {
      var candidate = byPid[pid];
      var dedicated = totals[pid];

      if (pid == ownProcessId)
      {
        continue;
      }

      if (string.IsNullOrEmpty(candidate.Name) || CleanupProcessPolicy.IsExcludedProcess(candidate.Name))
      {
        continue;
      }

      if (dedicated < MinDedicatedBytes)
      {
        continue;
      }

      if (!utilization.TryGetValue(pid, out var gpuUtil) || double.IsNaN(gpuUtil) || gpuUtil < 0)
      {
        continue;
      }

      if (!CleanupProcessPolicy.IsFullyIdle(
              candidate.Age,
              gpuUtil,
              candidate.CpuPercent,
              candidate.IoDeltaBytes,
              candidate.HasOnScreenGui,
              candidate.HasBackgroundGuiWindow,
              candidate.HasActiveAudioSession,
              candidate.IdleDuration))
      {
        continue;
      }

      items.Add(new CleanupItem
      {
        Kind = CleanupItemKind.CloseProcess,
        Scope = CleanupScope.Vram,
        ProcessId = pid,
        ForceClose = true,
        Title = $"{candidate.Name} (PID {pid})",
        SizeBytes = dedicated,
        Description = $"Holds {CleanupFormat.FormatBytes(dedicated)} of VRAM but is not using the GPU ({gpuUtil.ToString("0.#", CultureInfo.InvariantCulture)}% activity). Closing it frees that VRAM for other apps.",
        ProcessStartTimeUtc = candidate.StartTimeUtc,
      });
    }

    return items.OrderByDescending(item => item.SizeBytes).ToList();
  }

  /// <summary>
  /// Scans running processes and returns VRAM cleanup suggestions for long-idle background
  /// processes that hold dedicated GPU memory. Never throws.
  /// </summary>
  public static IReadOnlyList<CleanupItem> Scan()
  {
    IReadOnlyList<CleanupItem> items = Array.Empty<CleanupItem>();
    try
    {
      var ownProcessId = Environment.ProcessId;
      var memory = GpuMemoryReader.ReadDedicatedMemory();

      var totals = new Dictionary<int, long>();
      foreach (var entry in memory)
      {
        totals[entry.ProcessId] = totals.TryGetValue(entry.ProcessId, out var existing)
            ? existing + entry.DedicatedBytes
            : entry.DedicatedBytes;
      }

      var candidatePids = totals
          .Where(pair => pair.Key > 0 && pair.Key != ownProcessId && pair.Value >= MinDedicatedBytes)
          .Select(pair => pair.Key)
          .ToList();
      if (candidatePids.Count == 0)
      {
        return items;
      }

      var gui = CleanupProcessPolicy.GetGuiWindowSnapshot();
      if (gui is null)
      {
        return items;
      }

      var audio = AudioSessionReader.GetProcessesWithActiveAudio();
      var parents = CleanupProcessPolicy.GetParentProcessIds();
      var nowUtc = DateTime.UtcNow;

      var before = new List<BeforeSample>(candidatePids.Count);
      foreach (int pid in candidatePids)
      {
        Process? process = null;
        try
        {
          process = Process.GetProcessById(pid);
          var name = process.ProcessName;
          var startTimeUtc = process.StartTime.ToUniversalTime();
          var age = CleanupProcessPolicy.GetProcessAge(process, nowUtc);
          var usage = CleanupProcessPolicy.GetTreeUsage(pid, gui, audio, parents);
          var cpuBefore = process.TotalProcessorTime;
          var ioBefore = CleanupProcessPolicy.TryReadIoBytes(process);
          if (ioBefore is null)
          {
            continue;
          }

          before.Add(new BeforeSample(
              pid,
              name,
              totals[pid],
              startTimeUtc,
              age,
              usage.HasOnScreenGui,
              usage.HasBackgroundGuiWindow,
              usage.HasActiveAudioSession,
              cpuBefore,
              ioBefore.Value));
        }
        catch
        {
          // Skip processes that cannot be inspected.
        }
        finally
        {
          process?.Dispose();
        }
      }

      if (before.Count == 0)
      {
        return items;
      }

      var utilization = GpuMemoryReader.ReadUtilizationPercent(candidatePids, UtilizationWindow);
      var afterUtc = DateTime.UtcNow;
      var tracker = CleanupIdleTracker.Instance;
      var candidates = new List<VramCandidate>(before.Count);

      foreach (var entry in before)
      {
        Process? process = null;
        try
        {
          process = Process.GetProcessById(entry.ProcessId);
          process.Refresh();
          var cpuAfter = process.TotalProcessorTime;
          var ioAfter = CleanupProcessPolicy.TryReadIoBytes(process);
          if (ioAfter is null)
          {
            continue;
          }

          var cpuPercent = CleanupProcessPolicy.CalculateCpuPercent(
              cpuAfter - entry.CpuBefore,
              UtilizationWindow);
          var ioDelta = Math.Max(0, ioAfter.Value - entry.IoBefore);
          var gpuUtil = utilization.TryGetValue(entry.ProcessId, out var value) ? value : double.NaN;

          var active = entry.HasOnScreenGui
              || entry.HasActiveAudioSession
              || double.IsNaN(gpuUtil)
              || gpuUtil >= MaxIdleUtilizationPercent
              || cpuPercent >= CleanupProcessPolicy.MaxIdleCpuPercent
              || ioDelta > CleanupProcessPolicy.MaxIdleIoBytesPerSample;

          tracker.ObserveProcess(entry.ProcessId, entry.StartTimeUtc, active, afterUtc);
          var idleDuration = tracker.GetIdleDuration(entry.ProcessId, entry.StartTimeUtc, afterUtc) ?? TimeSpan.Zero;

          candidates.Add(new VramCandidate(
              entry.ProcessId,
              entry.Name,
              entry.DedicatedBytes,
              entry.Age,
              idleDuration,
              cpuPercent,
              ioDelta,
              entry.HasOnScreenGui,
              entry.HasBackgroundGuiWindow,
              entry.HasActiveAudioSession,
              entry.StartTimeUtc));
        }
        catch
        {
          // Skip processes that cannot be sampled.
        }
        finally
        {
          process?.Dispose();
        }
      }

      items = BuildItems(candidates, utilization, ownProcessId);
      return items;
    }
    catch
    {
      return items;
    }
  }

  private sealed record BeforeSample(
      int ProcessId,
      string Name,
      long DedicatedBytes,
      DateTime StartTimeUtc,
      TimeSpan Age,
      bool HasOnScreenGui,
      bool HasBackgroundGuiWindow,
      bool HasActiveAudioSession,
      TimeSpan CpuBefore,
      long IoBefore);
}

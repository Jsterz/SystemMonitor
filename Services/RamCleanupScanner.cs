using System.Diagnostics;
using SystemMonitor.Models;

namespace SystemMonitor.Services;

/// <summary>Scans running processes and suggests RAM cleanup actions.</summary>
public static class RamCleanupScanner
{
  /// <summary>Minimum working set (100 MB) for a process to be suggested for trimming.</summary>
  public const long MinWorkingSetBytes = 104_857_600;

  /// <summary>Window over which CPU and I/O activity are sampled for each candidate process.</summary>
  public static readonly TimeSpan CpuSampleWindow = TimeSpan.FromMilliseconds(250);

  /// <summary>Snapshot of a process captured during a scan, used to build cleanup items.</summary>
  internal sealed record ProcessCandidate(
      int ProcessId,
      string Name,
      long WorkingSetBytes,
      TimeSpan Age,
      TimeSpan IdleDuration,
      double CpuPercent,
      long IoDeltaBytes,
      bool HasOnScreenGui,
      bool HasBackgroundGuiWindow,
      bool HasActiveAudioSession,
      DateTime StartTimeUtc);

  /// <summary>Returns true when the process name is a protected or system process that must not be touched.</summary>
  internal static bool IsExcludedProcess(string? processName) =>
      CleanupProcessPolicy.IsExcludedProcess(processName);

  /// <summary>
  /// Builds trim-process cleanup items from sampled candidates, keeping only long-idle
  /// background processes, sorted by working set descending.
  /// </summary>
  internal static IReadOnlyList<CleanupItem> BuildItems(IReadOnlyList<ProcessCandidate> candidates, int ownProcessId)
  {
    var items = new List<CleanupItem>();
    if (candidates is null)
    {
      return items;
    }

    foreach (var candidate in candidates)
    {
      if (candidate is null)
      {
        continue;
      }

      if (candidate.ProcessId <= 4 || candidate.ProcessId == ownProcessId)
      {
        continue;
      }

      if (string.IsNullOrEmpty(candidate.Name) || IsExcludedProcess(candidate.Name))
      {
        continue;
      }

      if (candidate.WorkingSetBytes < MinWorkingSetBytes)
      {
        continue;
      }

      if (!CleanupProcessPolicy.IsFullyIdle(
              candidate.Age,
              0,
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
        Kind = CleanupItemKind.TrimProcess,
        Scope = CleanupScope.Ram,
        ProcessId = candidate.ProcessId,
        ProcessStartTimeUtc = candidate.StartTimeUtc,
        Title = $"{candidate.Name} (PID {candidate.ProcessId})",
        Description = $"Uses {CleanupFormat.FormatBytes(candidate.WorkingSetBytes)} of RAM; unused pages can be moved out of memory without closing it.",
        SizeBytes = candidate.WorkingSetBytes,
      });
    }

    return items.OrderByDescending(item => item.SizeBytes).ToList();
  }

  /// <summary>
  /// Scans running processes and returns RAM cleanup suggestions: garbage collection first,
  /// then long-idle background processes whose unused memory can be released without closing them.
  /// </summary>
  public static IReadOnlyList<CleanupItem> Scan()
  {
    var items = new List<CleanupItem>
    {
      new()
      {
        Kind = CleanupItemKind.CollectGarbage,
        Scope = CleanupScope.Ram,
        Title = "System Monitor garbage collection",
        Description = "Runs a full .NET garbage collection inside System Monitor to return unused memory to Windows.",
        SizeBytes = Math.Max(0, GC.GetTotalMemory(false)),
      },
    };

    try
    {
      var gui = CleanupProcessPolicy.GetGuiWindowSnapshot();
      if (gui is null)
      {
        return items;
      }

      var audio = AudioSessionReader.GetProcessesWithActiveAudio();
      var parents = CleanupProcessPolicy.GetParentProcessIds();

      Process[] processes;
      try
      {
        processes = Process.GetProcesses();
      }
      catch
      {
        return items;
      }

      var nowUtc = DateTime.UtcNow;
      var kept = new List<KeptProcess>();
      var candidates = new List<ProcessCandidate>();

      try
      {
        foreach (var process in processes)
        {
          try
          {
            int id;
            try
            {
              id = process.Id;
            }
            catch
            {
              continue;
            }

            if (id <= 4 || id == Environment.ProcessId)
            {
              continue;
            }

            string name;
            try
            {
              name = process.ProcessName;
            }
            catch
            {
              continue;
            }

            if (IsExcludedProcess(name))
            {
              continue;
            }

            long workingSet;
            try
            {
              workingSet = process.WorkingSet64;
            }
            catch
            {
              continue;
            }

            if (workingSet < MinWorkingSetBytes)
            {
              continue;
            }

            DateTime startTimeUtc;
            TimeSpan cpuBefore;
            try
            {
              startTimeUtc = process.StartTime.ToUniversalTime();
              cpuBefore = process.TotalProcessorTime;
            }
            catch
            {
              continue;
            }

            long? ioBefore = CleanupProcessPolicy.TryReadIoBytes(process);
            if (ioBefore is null)
            {
              continue;
            }

            var usage = CleanupProcessPolicy.GetTreeUsage(id, gui, audio, parents);
            var age = CleanupProcessPolicy.GetProcessAge(process, nowUtc);
            kept.Add(new KeptProcess(
                process,
                id,
                name,
                workingSet,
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
            // Skip any process that fails while being evaluated.
          }
        }

        if (kept.Count > 0)
        {
          Thread.Sleep(CpuSampleWindow);
        }

        var tracker = CleanupIdleTracker.Instance;
        foreach (var entry in kept)
        {
          try
          {
            TimeSpan cpuAfter;
            long? ioAfter;
            try
            {
              entry.Process.Refresh();
              cpuAfter = entry.Process.TotalProcessorTime;
              ioAfter = CleanupProcessPolicy.TryReadIoBytes(entry.Process);
            }
            catch
            {
              continue;
            }

            if (ioAfter is null)
            {
              continue;
            }

            double cpuPercent = CleanupProcessPolicy.CalculateCpuPercent(
                cpuAfter - entry.CpuBefore,
                CpuSampleWindow);
            long ioDelta = Math.Max(0, ioAfter.Value - entry.IoBefore);

            bool active = entry.HasOnScreenGui
                || entry.HasActiveAudioSession
                || cpuPercent >= CleanupProcessPolicy.MaxIdleCpuPercent
                || ioDelta > CleanupProcessPolicy.MaxIdleIoBytesPerSample;

            tracker.ObserveProcess(entry.ProcessId, entry.StartTimeUtc, active, nowUtc);
            var idleDuration = tracker.GetIdleDuration(entry.ProcessId, entry.StartTimeUtc, nowUtc) ?? TimeSpan.Zero;

            candidates.Add(new ProcessCandidate(
                entry.ProcessId,
                entry.Name,
                entry.WorkingSetBytes,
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
            // Skip any process that fails while being sampled.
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

      items.AddRange(BuildItems(candidates, Environment.ProcessId));
      return items;
    }
    catch
    {
      return items;
    }
  }

  private sealed record KeptProcess(
      Process Process,
      int ProcessId,
      string Name,
      long WorkingSetBytes,
      DateTime StartTimeUtc,
      TimeSpan Age,
      bool HasOnScreenGui,
      bool HasBackgroundGuiWindow,
      bool HasActiveAudioSession,
      TimeSpan CpuBefore,
      long IoBefore);
}

using System.Diagnostics;
using SystemMonitor.Models;

namespace SystemMonitor.Services;

/// <summary>Scans running processes and suggests RAM cleanup actions.</summary>
public static class RamCleanupScanner
{
  /// <summary>Minimum working set (100 MB) for a process to be suggested for closing.</summary>
  public const long MinWorkingSetBytes = 104_857_600;

  /// <summary>Snapshot of a process captured during a scan, used to build cleanup items.</summary>
  internal sealed record ProcessCandidate(
      int ProcessId,
      string Name,
      long WorkingSetBytes,
      DateTime StartTimeUtc,
      string? ExecutablePath = null,
      string? FileDescription = null,
      string? CompanyName = null,
      string? ParentName = null,
      int ParentProcessId = 0,
      bool HasWindow = false);

  /// <summary>Returns true when the process name is a protected or system process that must not be touched.</summary>
  internal static bool IsExcludedProcess(string? processName) =>
      CleanupProcessPolicy.IsExcludedProcess(processName);

  /// <summary>
  /// Builds close-process cleanup items from scanned candidates, keeping only eligible
  /// non-critical processes, sorted by working set descending.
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

      if (candidate.StartTimeUtc == default)
      {
        continue;
      }

      items.Add(new CleanupItem
      {
        Kind = CleanupItemKind.CloseProcess,
        Scope = CleanupScope.Ram,
        ProcessId = candidate.ProcessId,
        ProcessStartTimeUtc = candidate.StartTimeUtc,
        ForceClose = true,
        Title = $"{candidate.Name} (PID {candidate.ProcessId})",
        Description = ProcessDescription.Describe(new ProcessFacts(
            candidate.Name,
            candidate.ProcessId,
            candidate.ExecutablePath,
            candidate.FileDescription,
            candidate.CompanyName,
            candidate.ParentName,
            candidate.ParentProcessId,
            candidate.HasWindow)),
        SizeBytes = candidate.WorkingSetBytes,
      });
    }

    return items.OrderByDescending(item => item.SizeBytes).ToList();
  }

  /// <summary>
  /// Scans running processes and returns RAM cleanup suggestions: garbage collection first,
  /// then every non-critical process using at least <see cref="MinWorkingSetBytes"/> of memory.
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

    Process[] processes;
    try
    {
      processes = Process.GetProcesses();
    }
    catch
    {
      return items;
    }

    var candidates = new List<ProcessCandidate>();

    IReadOnlyDictionary<int, int> parentIds = ProcessInfoReader.ReadParentIds();
    IReadOnlyDictionary<int, string> processNames = ProcessInfoReader.ReadProcessNames();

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

          if (string.IsNullOrEmpty(name) || IsExcludedProcess(name))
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
          try
          {
            startTimeUtc = process.StartTime.ToUniversalTime();
          }
          catch
          {
            continue;
          }

          ProcessFacts facts = ProcessInfoReader.Read(process, id, name, parentIds, processNames);
          candidates.Add(new ProcessCandidate(
              id,
              name,
              workingSet,
              startTimeUtc,
              facts.ExecutablePath,
              facts.FileDescription,
              facts.CompanyName,
              facts.ParentName,
              facts.ParentProcessId,
              facts.HasWindow));
        }
        catch
        {
          // Skip any process that fails while being evaluated.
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
}

using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using SystemMonitor.Models;

namespace SystemMonitor.Services;

/// <summary>Scans running processes and suggests VRAM cleanup actions for processes holding dedicated GPU memory.</summary>
public static class VramCleanupScanner
{
  /// <summary>Snapshot of a process captured during a scan, used to build VRAM cleanup items.</summary>
  internal sealed record VramCandidate(
      int ProcessId,
      string Name,
      long DedicatedBytes,
      DateTime StartTimeUtc,
      long WorkingSetBytes = 0,
      string? ExecutablePath = null,
      string? FileDescription = null,
      string? CompanyName = null,
      string? ParentName = null,
      int ParentProcessId = 0,
      bool HasWindow = false,
      string? OpenPath = null);

  /// <summary>
  /// Builds VRAM cleanup items from sampled candidates, sorted by total RAM plus dedicated VRAM descending.
  /// Entries for the same process id are summed before filtering.
  /// </summary>
  internal static IReadOnlyList<CleanupItem> BuildItems(
      IReadOnlyList<VramCandidate> candidates,
      int ownProcessId,
      IReadOnlySet<int>? runningProcessIds = null)
  {
    var items = new List<CleanupItem>();
    if (candidates is null)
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
      var total = totals[pid];

      if (pid == ownProcessId || pid <= 4)
      {
        continue;
      }

      if (CleanupProcessPolicy.IsChildProcess(candidate.ParentProcessId, candidate.ParentName, runningProcessIds))
      {
        continue;
      }

      if (string.IsNullOrEmpty(candidate.Name) || CleanupProcessPolicy.IsExcludedProcess(candidate.Name))
      {
        continue;
      }

      if (total <= 0)
      {
        continue;
      }

      if (candidate.StartTimeUtc == default)
      {
        continue;
      }

      ProcessDescriptionParts description = ProcessDescription.DescribeParts(new ProcessFacts(
          candidate.Name,
          pid,
          candidate.ExecutablePath,
          candidate.FileDescription,
          candidate.CompanyName,
          candidate.ParentName,
          candidate.ParentProcessId,
          candidate.HasWindow));
      items.Add(new CleanupItem
      {
        Kind = CleanupItemKind.CloseProcess,
        Scope = CleanupScope.Vram,
        ProcessId = pid,
        ProcessStartTimeUtc = candidate.StartTimeUtc,
        OpenPath = candidate.OpenPath ?? candidate.ExecutablePath,
        ForceClose = true,
        SizeBytes = Math.Max(0, candidate.WorkingSetBytes),
        VramBytes = total,
        Title = $"{candidate.Name} (PID {pid})",
        Publisher = description.Publisher ?? "",
        Description = description.Purpose,
      });
    }

    return items.OrderByDescending(item => item.SizeBytes + item.VramBytes).ToList();
  }

  /// <summary>
  /// Scans running processes and returns VRAM cleanup suggestions for every process holding
  /// dedicated GPU memory. Never throws.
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

      var parentIds = ProcessInfoReader.ReadParentIds();
      var names = ProcessInfoReader.ReadProcessNames();

      var candidates = new List<VramCandidate>();
      foreach (var pair in totals)
      {
        int pid = pair.Key;
        long total = pair.Value;
        if (total <= 0 || pid <= 4 || pid == ownProcessId)
        {
          continue;
        }

        Process? process = null;
        try
        {
          process = Process.GetProcessById(pid);
          var name = process.ProcessName;
          var startTimeUtc = process.StartTime.ToUniversalTime();
          if (string.IsNullOrEmpty(name) || CleanupProcessPolicy.IsExcludedProcess(name))
          {
            continue;
          }

          long workingSetBytes = 0;
          try
          {
            workingSetBytes = process.WorkingSet64;
          }
          catch
          {
            workingSetBytes = 0;
          }

          var facts = ProcessInfoReader.Read(process, pid, name, parentIds, names);
          candidates.Add(new VramCandidate(
              pid,
              name,
              total,
              startTimeUtc,
              workingSetBytes,
              facts.ExecutablePath,
              facts.FileDescription,
              facts.CompanyName,
              facts.ParentName,
              facts.ParentProcessId,
              facts.HasWindow));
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

      items = BuildItems(candidates, ownProcessId, new HashSet<int>(names.Keys));
      return items;
    }
    catch
    {
      return items;
    }
  }
}

using System.Diagnostics;

namespace SystemMonitor.Services;

/// <summary>Dedicated GPU memory usage for a single process.</summary>
/// <param name="ProcessId">The process identifier.</param>
/// <param name="DedicatedBytes">Dedicated GPU memory in bytes.</param>
public sealed record ProcessGpuMemory(int ProcessId, long DedicatedBytes);

/// <summary>
/// Reads per-process GPU memory and utilization from Windows performance counters.
/// All methods are best-effort and never throw.
/// </summary>
public static class GpuMemoryReader
{
  /// <summary>Performance counter category for per-process GPU memory.</summary>
  public const string ProcessMemoryCategory = "GPU Process Memory";

  /// <summary>Counter name for dedicated GPU memory usage.</summary>
  public const string DedicatedUsageCounter = "Dedicated Usage";

  /// <summary>Performance counter category for GPU engine utilization.</summary>
  public const string EngineCategory = "GPU Engine";

  /// <summary>Counter name for GPU engine utilization percentage.</summary>
  public const string UtilizationCounter = "Utilization Percentage";

  /// <summary>Extracts the process id from a GPU performance counter instance name.</summary>
  internal static int? ParseProcessId(string instanceName)
  {
    if (string.IsNullOrEmpty(instanceName))
    {
      return null;
    }

    var tokens = instanceName.Split('_');
    for (var i = 0; i < tokens.Length - 1; i++)
    {
      if (tokens[i] == "pid" && int.TryParse(tokens[i + 1], out var pid))
      {
        return pid;
      }
    }

    return null;
  }

  /// <summary>Reads dedicated GPU memory per process. Never throws.</summary>
  public static IReadOnlyList<ProcessGpuMemory> ReadDedicatedMemory()
  {
    var totals = new Dictionary<int, long>();
    try
    {
      if (!PerformanceCounterCategory.Exists(ProcessMemoryCategory))
      {
        return Array.Empty<ProcessGpuMemory>();
      }

      var category = new PerformanceCounterCategory(ProcessMemoryCategory);
      foreach (var instanceName in category.GetInstanceNames())
      {
        var pid = ParseProcessId(instanceName);
        if (pid is null)
        {
          continue;
        }

        PerformanceCounter? counter = null;
        var value = 0d;
        try
        {
          counter = new PerformanceCounter(ProcessMemoryCategory, DedicatedUsageCounter, instanceName, readOnly: true);
          value = counter.NextValue();
        }
        catch
        {
          // Treat unreadable counters as zero.
          value = 0;
        }
        finally
        {
          counter?.Dispose();
        }

        var bytes = (long)value;
        totals[pid.Value] = totals.TryGetValue(pid.Value, out var existing) ? existing + bytes : bytes;
      }
    }
    catch
    {
      // Return whatever was collected so far.
    }

    var results = new List<ProcessGpuMemory>(totals.Count);
    foreach (var pair in totals)
    {
      results.Add(new ProcessGpuMemory(pair.Key, pair.Value));
    }

    return results;
  }

  /// <summary>
  /// Samples GPU engine utilization for the given processes over the specified window.
  /// Values may exceed 100 when several engines are summed. Never throws.
  /// </summary>
  public static IReadOnlyDictionary<int, double> ReadUtilizationPercent(IReadOnlyCollection<int> processIds, TimeSpan window)
  {
    var results = new Dictionary<int, double>();
    if (processIds.Count == 0)
    {
      return results;
    }

    var wanted = new HashSet<int>(processIds);
    var counters = new List<(int ProcessId, PerformanceCounter Counter)>();
    try
    {
      if (!PerformanceCounterCategory.Exists(EngineCategory))
      {
        return results;
      }

      var category = new PerformanceCounterCategory(EngineCategory);
      foreach (var instanceName in category.GetInstanceNames())
      {
        var pid = ParseProcessId(instanceName);
        if (pid is null || !wanted.Contains(pid.Value))
        {
          continue;
        }

        try
        {
          var counter = new PerformanceCounter(EngineCategory, UtilizationCounter, instanceName, readOnly: true);
          counters.Add((pid.Value, counter));
        }
        catch
        {
          // Skip counters that cannot be created.
        }
      }

      foreach (var entry in counters)
      {
        try
        {
          entry.Counter.NextValue();
        }
        catch
        {
          // Warm-up failure is ignored; the second read may still succeed.
        }
      }

      Thread.Sleep(window);

      foreach (var entry in counters)
      {
        try
        {
          var value = entry.Counter.NextValue();
          results[entry.ProcessId] = results.TryGetValue(entry.ProcessId, out var existing) ? existing + value : value;
        }
        catch
        {
          // Skip failed counters.
        }
      }
    }
    catch
    {
      return new Dictionary<int, double>();
    }
    finally
    {
      foreach (var entry in counters)
      {
        entry.Counter.Dispose();
      }
    }

    return results;
  }
}

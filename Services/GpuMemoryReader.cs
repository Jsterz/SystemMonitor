using System.Diagnostics;
using System.Management;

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

  private const string WmiScopePath = @"\\.\root\cimv2";

  private const string GpuProcessMemoryWmiQuery =
    "SELECT Name, DedicatedUsage FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUProcessMemory";

  private const string GpuEngineWmiQuery =
    "SELECT Name, UtilizationPercentage FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine";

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

  /// <summary>
  /// Aggregates raw dedicated-memory rows per process, skipping rows without a valid
  /// process id and rows with non-positive or non-finite byte values.
  /// </summary>
  internal static IReadOnlyList<ProcessGpuMemory> AggregateDedicated(
    IEnumerable<(string InstanceName, double DedicatedBytes)> rows)
  {
    var totals = new Dictionary<int, long>();
    if (rows is null)
    {
      return Array.Empty<ProcessGpuMemory>();
    }

    foreach (var row in rows)
    {
      var pid = ParseProcessId(row.InstanceName);
      if (pid is null)
      {
        continue;
      }

      var bytes = row.DedicatedBytes;
      if (double.IsNaN(bytes) || double.IsInfinity(bytes) || bytes <= 0 || bytes >= (double)long.MaxValue)
      {
        continue;
      }

      var value = (long)bytes;
      if (totals.TryGetValue(pid.Value, out var existing))
      {
        // Saturate instead of overflowing when summing per-process totals.
        totals[pid.Value] = existing > long.MaxValue - value ? long.MaxValue : existing + value;
      }
      else
      {
        totals[pid.Value] = value;
      }
    }

    var results = new List<ProcessGpuMemory>(totals.Count);
    foreach (var pair in totals)
    {
      results.Add(new ProcessGpuMemory(pair.Key, pair.Value));
    }

    return results;
  }

  /// <summary>Reads dedicated GPU memory per process. Never throws.</summary>
  public static IReadOnlyList<ProcessGpuMemory> ReadDedicatedMemory()
  {
    try
    {
      if (!TryCategoryExists(ProcessMemoryCategory))
      {
        return ReadDedicatedMemoryFromWmi();
      }

      var rows = new List<(string InstanceName, double DedicatedBytes)>();
      try
      {
        var category = new PerformanceCounterCategory(ProcessMemoryCategory);
        foreach (var instanceName in category.GetInstanceNames())
        {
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

          rows.Add((instanceName, value));
        }
      }
      catch
      {
        // Return whatever was collected so far.
      }

      return AggregateDedicated(rows);
    }
    catch
    {
      return Array.Empty<ProcessGpuMemory>();
    }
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
      if (!TryCategoryExists(EngineCategory))
      {
        return ReadUtilizationPercentFromWmi(wanted, window);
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

  private static bool TryCategoryExists(string categoryName)
  {
    try
    {
      return PerformanceCounterCategory.Exists(categoryName);
    }
    catch
    {
      // Localized Windows category names can make the lookup throw; treat as missing.
      return false;
    }
  }

  private static IReadOnlyList<ProcessGpuMemory> ReadDedicatedMemoryFromWmi()
  {
    var rows = new List<(string InstanceName, double DedicatedBytes)>();
    try
    {
      using var searcher = new ManagementObjectSearcher(
        new ManagementScope(WmiScopePath),
        new ObjectQuery(GpuProcessMemoryWmiQuery));

      using var collection = searcher.Get();
      foreach (ManagementBaseObject item in collection)
      {
        using (item)
        {
          try
          {
            var name = Convert.ToString(item["Name"]) ?? string.Empty;
            var bytes = Convert.ToDouble(item["DedicatedUsage"]);
            rows.Add((name, bytes));
          }
          catch
          {
            // Skip malformed rows.
          }
        }
      }
    }
    catch
    {
      // Return whatever was collected.
    }

    return AggregateDedicated(rows);
  }

  private static IReadOnlyDictionary<int, double> ReadUtilizationPercentFromWmi(HashSet<int> wanted, TimeSpan window)
  {
    var results = new Dictionary<int, double>();
    try
    {
      Thread.Sleep(window);

      using var searcher = new ManagementObjectSearcher(
        new ManagementScope(WmiScopePath),
        new ObjectQuery(GpuEngineWmiQuery));

      using var collection = searcher.Get();
      foreach (ManagementBaseObject item in collection)
      {
        using (item)
        {
          try
          {
            var name = Convert.ToString(item["Name"]) ?? string.Empty;
            var pid = ParseProcessId(name);
            if (pid is null || !wanted.Contains(pid.Value))
            {
              continue;
            }

            var value = Convert.ToDouble(item["UtilizationPercentage"]);
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
              continue;
            }

            results[pid.Value] = results.TryGetValue(pid.Value, out var existing) ? existing + value : value;
          }
          catch
          {
            // Skip malformed rows.
          }
        }
      }
    }
    catch
    {
      return new Dictionary<int, double>();
    }

    return results;
  }
}

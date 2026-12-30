using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace SystemMonitor.Services;

/// <summary>Reads process metadata for descriptions, tolerating access failures.</summary>
public static class ProcessInfoReader
{
  /// <summary>Returns child PID to parent PID mappings. Empty on failure; never throws.</summary>
  public static IReadOnlyDictionary<int, int> ReadParentIds()
  {
    try
    {
      return CleanupProcessPolicy.GetParentProcessIds();
    }
    catch
    {
      return new Dictionary<int, int>();
    }
  }

  /// <summary>Snapshots all running processes as PID to process name. Empty on failure; never throws.</summary>
  public static IReadOnlyDictionary<int, string> ReadProcessNames()
  {
    var names = new Dictionary<int, string>();
    Process[] processes;
    try
    {
      processes = Process.GetProcesses();
    }
    catch
    {
      return names;
    }

    foreach (Process process in processes)
    {
      try
      {
        if (process is null)
        {
          continue;
        }

        int id = process.Id;
        string? name = process.ProcessName;
        if (id > 0 && !string.IsNullOrWhiteSpace(name))
        {
          names[id] = name;
        }
      }
      catch
      {
        // Skip processes that cannot be inspected or have exited.
      }
      finally
      {
        try
        {
          process?.Dispose();
        }
        catch
        {
          // Ignore dispose failures.
        }
      }
    }

    return names;
  }

  /// <summary>Reads descriptive facts for a single process. Never throws.</summary>
  public static ProcessFacts Read(
      Process process,
      int processId,
      string name,
      IReadOnlyDictionary<int, int> parentIds,
      IReadOnlyDictionary<int, string> processNames)
  {
    string? path = null;
    string? fileDescription = null;
    string? company = null;
    int parentPid = 0;
    string? parentName = null;
    bool hasWindow = false;

    try
    {
      string? mainModulePath = process?.MainModule?.FileName;
      if (!string.IsNullOrWhiteSpace(mainModulePath))
      {
        path = mainModulePath;
      }
    }
    catch
    {
      // Elevated or protected process.
    }

    if (path is not null)
    {
      try
      {
        FileVersionInfo versionInfo = FileVersionInfo.GetVersionInfo(path);
        fileDescription = BlankToNull(versionInfo.FileDescription);
        company = BlankToNull(versionInfo.CompanyName);
      }
      catch
      {
        // Version information could not be read.
      }
    }

    try
    {
      if (parentIds is not null && parentIds.TryGetValue(processId, out int pid))
      {
        parentPid = pid;
      }
    }
    catch
    {
      parentPid = 0;
    }

    try
    {
      if (parentPid > 4 && processNames is not null && processNames.TryGetValue(parentPid, out string? found))
      {
        parentName = BlankToNull(found);
      }
    }
    catch
    {
      parentName = null;
    }

    try
    {
      hasWindow = process is not null && process.MainWindowHandle != IntPtr.Zero;
    }
    catch
    {
      hasWindow = false;
    }

    return new ProcessFacts(
        name ?? string.Empty,
        processId,
        path,
        fileDescription,
        company,
        parentName,
        parentPid,
        hasWindow);
  }

  private static string? BlankToNull(string? value) =>
      string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

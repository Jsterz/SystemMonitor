using System.Collections.Generic;
using System.Linq;
using SystemMonitor.Models;

namespace SystemMonitor.Services;

/// <summary>Aggregates cleanup candidates for a scope from the individual scanners.</summary>
public static class CleanupScanService
{
  /// <summary>Maximum number of items kept per storage cleanup category.</summary>
  public const int MaxItemsPerCategory = 200;

  /// <summary>Returns the largest items up to the given maximum, sorted by size descending.</summary>
  internal static IReadOnlyList<CleanupItem> Cap(IReadOnlyList<CleanupItem> items, int max)
  {
    return items.OrderByDescending(i => i.SizeBytes).Take(max).ToList();
  }

  /// <summary>
  /// Combines RAM and VRAM process suggestions into a single RAM-scoped list: non-process RAM items keep
  /// their order, matching processes are merged with their VRAM usage, and VRAM-only processes are added
  /// as RAM-scoped items. Process items are sorted by RAM plus VRAM bytes descending after non-process items.
  /// </summary>
  internal static IReadOnlyList<CleanupItem> MergeProcessItems(
      IReadOnlyList<CleanupItem> ramItems,
      IReadOnlyList<CleanupItem> vramItems)
  {
    var result = new List<CleanupItem>();
    var matchedVramPids = new HashSet<int>();
    var vramByPid = new Dictionary<int, CleanupItem>();
    foreach (var item in vramItems)
    {
      if (item.Kind == CleanupItemKind.CloseProcess)
      {
        vramByPid.TryAdd(item.ProcessId, item);
      }
    }

    var processItems = new List<CleanupItem>();
    foreach (var item in ramItems)
    {
      if (item.Kind != CleanupItemKind.CloseProcess)
      {
        result.Add(item);
        continue;
      }

      if (vramByPid.TryGetValue(item.ProcessId, out var vram) &&
          Math.Abs((item.ProcessStartTimeUtc - vram.ProcessStartTimeUtc).TotalSeconds) <= 1)
      {
        matchedVramPids.Add(item.ProcessId);
        processItems.Add(Copy(item, CleanupScope.Ram, vramBytes: vram.VramBytes > 0 ? vram.VramBytes : item.VramBytes));
      }
      else
      {
        processItems.Add(Copy(item, CleanupScope.Ram));
      }
    }

    foreach (var pair in vramByPid)
    {
      if (!matchedVramPids.Contains(pair.Key))
      {
        processItems.Add(Copy(pair.Value, CleanupScope.Ram));
      }
    }

    result.AddRange(processItems.OrderByDescending(item => item.SizeBytes + item.VramBytes));
    return result;
  }

  /// <summary>
  /// Removes close-process items that are live children of a running non-shell parent process.
  /// Non-process items are returned unchanged.
  /// </summary>
  internal static IReadOnlyList<CleanupItem> FilterOutChildProcesses(
      IReadOnlyList<CleanupItem> items,
      IReadOnlyDictionary<int, int> parentByPid,
      IReadOnlyDictionary<int, string> namesByPid)
  {
    var result = new List<CleanupItem>();
    if (items is null)
    {
      return result;
    }

    parentByPid ??= new Dictionary<int, int>();
    namesByPid ??= new Dictionary<int, string>();
    var runningIds = new HashSet<int>(parentByPid.Keys);

    foreach (var item in items)
    {
      if (item is null)
      {
        continue;
      }

      if (item.Kind != CleanupItemKind.CloseProcess)
      {
        result.Add(item);
        continue;
      }

      int parentPid = parentByPid.TryGetValue(item.ProcessId, out int pid) ? pid : 0;
      string? parentName = namesByPid.TryGetValue(parentPid, out string? name) ? name : null;
      if (CleanupProcessPolicy.IsChildProcess(parentPid, parentName, runningIds))
      {
        continue;
      }

      result.Add(item);
    }

    return result;
  }

  private static CleanupItem Copy(CleanupItem source, CleanupScope scope, long? vramBytes = null)
  {
    return new CleanupItem
    {
      Kind = source.Kind,
      Scope = scope,
      Title = source.Title,
      Description = source.Description,
      Publisher = source.Publisher,
      TargetPath = source.TargetPath,
      OpenPath = source.OpenPath,
      ProcessId = source.ProcessId,
      ProcessStartTimeUtc = source.ProcessStartTimeUtc,
      LastWriteTimeUtc = source.LastWriteTimeUtc,
      SizeBytes = source.SizeBytes,
      VramBytes = vramBytes ?? source.VramBytes,
      ForceClose = source.ForceClose,
      PruneEmptyParents = source.PruneEmptyParents,
      RegistryPath = source.RegistryPath,
      RegistryValueName = source.RegistryValueName,
      RegistryValue = source.RegistryValue,
    };
  }

  /// <summary>Scans for cleanup candidates in the given scope.</summary>
  public static IReadOnlyList<CleanupItem> Scan(CleanupScope scope, DateTime nowUtc, StorageScanOptions? options = null)
  {
    switch (scope)
    {
      case CleanupScope.Ram:
      {
        IReadOnlyList<CleanupItem> ram = RamCleanupScanner.Scan();
        IReadOnlyList<CleanupItem> vram;
        try
        {
          vram = VramCleanupScanner.Scan();
        }
        catch
        {
          vram = Array.Empty<CleanupItem>();
        }

        IReadOnlyList<CleanupItem> merged = MergeProcessItems(ram, vram);
        return FilterOutChildProcesses(
            merged,
            ProcessInfoReader.ReadParentIds(),
            ProcessInfoReader.ReadProcessNames());
      }
      case CleanupScope.Vram:
        return FilterOutChildProcesses(
            VramCleanupScanner.Scan(),
            ProcessInfoReader.ReadParentIds(),
            ProcessInfoReader.ReadProcessNames());
      case CleanupScope.Storage:
        return ScanStorage(nowUtc, options);
      case CleanupScope.SystemTray:
        return TrayCleanupScanner.ScanRegistry();
      default:
        return Array.Empty<CleanupItem>();
    }
  }

  private static IReadOnlyList<CleanupItem> ScanStorage(DateTime nowUtc, StorageScanOptions? options)
  {
    options ??= new StorageScanOptions();
    var tokens = options.InstalledTokens ?? LeftoverAppDataScanner.ReadInstalledTokens();
    var items = new List<CleanupItem>();

    Append(items, () => StorageCleanupScanner.ScanTempFiles(options.TempRoot, nowUtc));
    Append(items, () => StorageCleanupScanner.ScanOldDownloads(options.DownloadsRoot, nowUtc));
    Append(items, () => ShortcutCleanupScanner.Scan(
      options.ShortcutRoots,
      options.ResolveShortcutTarget ?? ShortcutCleanupScanner.ResolveTarget));
    Append(items, () => StorageCleanupScanner.ScanEmptyFolders(options.EmptyFolderRoots, nowUtc));
    Append(items, () => LeftoverAppDataScanner.Scan(options.AppDataRoots, nowUtc, tokens));

    return items;
  }

  private static void Append(List<CleanupItem> items, Func<IReadOnlyList<CleanupItem>> scan)
  {
    try
    {
      items.AddRange(Cap(scan(), MaxItemsPerCategory));
    }
    catch
    {
      // Skip a category that fails so the remaining categories still return results.
    }
  }
}

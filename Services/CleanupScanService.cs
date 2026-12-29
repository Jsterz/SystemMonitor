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

  /// <summary>Scans for cleanup candidates in the given scope.</summary>
  public static IReadOnlyList<CleanupItem> Scan(CleanupScope scope, DateTime nowUtc, StorageScanOptions? options = null)
  {
    switch (scope)
    {
      case CleanupScope.Ram:
        return RamCleanupScanner.Scan();
      case CleanupScope.Vram:
        return VramCleanupScanner.Scan();
      case CleanupScope.Storage:
        return ScanStorage(nowUtc, options);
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

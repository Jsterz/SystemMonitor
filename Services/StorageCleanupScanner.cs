using System.Globalization;
using SystemMonitor.Models;

namespace SystemMonitor.Services;

/// <summary>Configurable roots and hooks used when scanning storage for cleanup candidates.</summary>
public sealed class StorageScanOptions
{
  /// <summary>Root directory scanned for stale temporary files and folders.</summary>
  public string TempRoot { get; init; } = Path.GetTempPath();

  /// <summary>Root directory scanned for stale downloaded files.</summary>
  public string DownloadsRoot { get; init; } = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
    "Downloads");

  /// <summary>Roots searched for old empty folders.</summary>
  public IReadOnlyList<string> EmptyFolderRoots { get; init; } = BuildEmptyFolderRoots();

  /// <summary>Roots searched for shortcut files.</summary>
  public IReadOnlyList<string> ShortcutRoots { get; init; } = NormalizeRoots(new[]
  {
    Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
    Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
    Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
    Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
  });

  /// <summary>Roots searched for application data folders.</summary>
  public IReadOnlyList<string> AppDataRoots { get; init; } = NormalizeRoots(new[]
  {
    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
  });

  /// <summary>Optional resolver that maps a shortcut file to its target path.</summary>
  public Func<string, string?>? ResolveShortcutTarget { get; init; }

  /// <summary>Optional set of tokens identifying installed applications.</summary>
  public IReadOnlySet<string>? InstalledTokens { get; init; }

  private static IReadOnlyList<string> BuildEmptyFolderRoots()
  {
    var roots = new List<string>();
    string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    if (!string.IsNullOrWhiteSpace(profile))
    {
      roots.Add(Path.Combine(profile, "Downloads"));
    }

    foreach (var folder in new[]
    {
      Environment.SpecialFolder.MyDocuments,
      Environment.SpecialFolder.Desktop,
      Environment.SpecialFolder.MyPictures,
      Environment.SpecialFolder.MyMusic,
      Environment.SpecialFolder.MyVideos,
    })
    {
      string path = Environment.GetFolderPath(folder);
      if (!string.IsNullOrWhiteSpace(path))
      {
        roots.Add(path);
      }
    }

    return NormalizeRoots(roots);
  }

  private static IReadOnlyList<string> NormalizeRoots(IEnumerable<string> roots)
  {
    return roots
      .Where(root => !string.IsNullOrWhiteSpace(root))
      .Distinct(StringComparer.OrdinalIgnoreCase)
      .ToArray();
  }
}

/// <summary>Scans file-system locations for stale data that can be safely deleted.</summary>
public static class StorageCleanupScanner
{
  /// <summary>Minimum age of temporary entries before they are suggested for deletion.</summary>
  public static readonly TimeSpan TempMinAge = TimeSpan.FromHours(24);

  /// <summary>Minimum age of downloaded files before they are suggested for deletion.</summary>
  public static readonly TimeSpan DownloadsMinAge = TimeSpan.FromDays(30);

  /// <summary>Minimum age of empty folders before they are suggested for deletion.</summary>
  public static readonly TimeSpan EmptyFolderMinAge = TimeSpan.FromDays(30);

  private static readonly HashSet<string> PartialDownloadExtensions = new(StringComparer.OrdinalIgnoreCase)
  {
    ".crdownload",
    ".part",
    ".partial",
    ".tmp",
    ".download",
  };

  /// <summary>Finds stale top-level entries in the temporary directory.</summary>
  public static IReadOnlyList<CleanupItem> ScanTempFiles(string tempRoot, DateTime nowUtc)
  {
    var items = new List<CleanupItem>();
    if (string.IsNullOrWhiteSpace(tempRoot) || !Directory.Exists(tempRoot))
    {
      return items;
    }

    string[] entries;
    try
    {
      entries = Directory.GetFileSystemEntries(tempRoot);
    }
    catch (Exception ex) when (IsIoOrAccessException(ex))
    {
      return items;
    }

    DateTime cutoff = nowUtc - TempMinAge;
    foreach (string entry in entries)
    {
      try
      {
        if (IsReparsePoint(entry))
        {
          continue;
        }

        FileAttributes attributes = File.GetAttributes(entry);
        if ((attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0)
        {
          continue;
        }

        bool isDirectory = (attributes & FileAttributes.Directory) != 0;
        DateTime lastWriteUtc;
        long sizeBytes;
        if (isDirectory)
        {
          var measured = MeasureDirectory(entry);
          lastWriteUtc = measured.NewestWriteUtc;
          if (lastWriteUtc > cutoff || FileInUseProbe.IsDirectoryInUse(entry))
          {
            continue;
          }

          sizeBytes = measured.SizeBytes;
        }
        else
        {
          lastWriteUtc = File.GetLastWriteTimeUtc(entry);
          if (lastWriteUtc > cutoff || FileInUseProbe.IsFileInUse(entry))
          {
            continue;
          }

          sizeBytes = new FileInfo(entry).Length;
        }

        string fullPath = Path.GetFullPath(entry);
        string date = lastWriteUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        items.Add(new CleanupItem
        {
          Kind = isDirectory ? CleanupItemKind.DeleteDirectory : CleanupItemKind.DeleteFile,
          Scope = CleanupScope.Storage,
          Title = fullPath,
          Description = $"Temporary {(isDirectory ? "folder" : "file")} last changed {date}; safe to delete because apps recreate temp data.",
          TargetPath = fullPath,
          SizeBytes = sizeBytes,
          LastWriteTimeUtc = lastWriteUtc,
        });
      }
      catch (Exception ex) when (IsIoOrAccessException(ex))
      {
        continue;
      }
    }

    return items.OrderByDescending(item => item.SizeBytes).ToList();
  }

  /// <summary>Finds stale top-level downloaded files that are likely superseded.</summary>
  public static IReadOnlyList<CleanupItem> ScanOldDownloads(string downloadsRoot, DateTime nowUtc)
  {
    var items = new List<CleanupItem>();
    if (string.IsNullOrWhiteSpace(downloadsRoot) || !Directory.Exists(downloadsRoot))
    {
      return items;
    }

    string[] files;
    try
    {
      files = Directory.GetFiles(downloadsRoot);
    }
    catch (Exception ex) when (IsIoOrAccessException(ex))
    {
      return items;
    }

    DateTime cutoff = nowUtc - DownloadsMinAge;
    foreach (string file in files)
    {
      try
      {
        if (IsReparsePoint(file))
        {
          continue;
        }

        FileAttributes attributes = File.GetAttributes(file);
        if ((attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0)
        {
          continue;
        }

        string extension = Path.GetExtension(file);
        if (PartialDownloadExtensions.Contains(extension))
        {
          continue;
        }

        DateTime lastWriteUtc = File.GetLastWriteTimeUtc(file);
        if (lastWriteUtc > cutoff || FileInUseProbe.IsFileInUse(file))
        {
          continue;
        }

        string fullPath = Path.GetFullPath(file);
        string date = lastWriteUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        items.Add(new CleanupItem
        {
          Kind = CleanupItemKind.DeleteFile,
          Scope = CleanupScope.Storage,
          Title = fullPath,
          Description = $"Downloaded file last changed {date}; likely superseded - delete it if you can download it again.",
          TargetPath = fullPath,
          SizeBytes = new FileInfo(file).Length,
          LastWriteTimeUtc = lastWriteUtc,
        });
      }
      catch (Exception ex) when (IsIoOrAccessException(ex))
      {
        continue;
      }
    }

    return items.OrderByDescending(item => item.SizeBytes).ToList();
  }

  /// <summary>Finds old empty folder trees beneath the given roots.</summary>
  public static IReadOnlyList<CleanupItem> ScanEmptyFolders(IReadOnlyList<string> roots, DateTime nowUtc)
  {
    var items = new List<CleanupItem>();
    if (roots is null)
    {
      return items;
    }

    DateTime cutoff = nowUtc - EmptyFolderMinAge;
    foreach (string root in roots)
    {
      if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
      {
        continue;
      }

      string[] subdirectories;
      try
      {
        subdirectories = Directory.GetDirectories(root);
      }
      catch (Exception ex) when (IsIoOrAccessException(ex))
      {
        continue;
      }

      foreach (string subdirectory in subdirectories)
      {
        if (IsReparsePoint(subdirectory) || IsHiddenOrSystem(subdirectory))
        {
          continue;
        }

        WalkEmptyFolders(subdirectory, cutoff, items);
      }
    }

    return items;
  }

  /// <summary>Returns true when the path exists and carries the reparse point attribute, or cannot be inspected.</summary>
  internal static bool IsReparsePoint(string path)
  {
    try
    {
      return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
    }
    catch (Exception)
    {
      return true;
    }
  }

  /// <summary>Measures the total file size and newest write time beneath a directory without following reparse points.</summary>
  internal static (long SizeBytes, DateTime NewestWriteUtc) MeasureDirectory(string path)
  {
    long total = 0;
    DateTime newest = DateTime.MinValue;
    var pending = new Stack<string>();
    pending.Push(path);
    while (pending.Count > 0)
    {
      string directory = pending.Pop();
      try
      {
        DateTime directoryWrite = Directory.GetLastWriteTimeUtc(directory);
        if (directoryWrite > newest)
        {
          newest = directoryWrite;
        }

        foreach (string file in Directory.EnumerateFiles(directory))
        {
          if (IsReparsePoint(file))
          {
            continue;
          }

          try
          {
            var info = new FileInfo(file);
            total += info.Length;
            DateTime fileWrite = info.LastWriteTimeUtc;
            if (fileWrite > newest)
            {
              newest = fileWrite;
            }
          }
          catch (Exception)
          {
            newest = DateTime.MaxValue;
          }
        }

        foreach (string subdirectory in Directory.EnumerateDirectories(directory))
        {
          if (IsReparsePoint(subdirectory))
          {
            continue;
          }

          pending.Push(subdirectory);
        }
      }
      catch (Exception)
      {
        newest = DateTime.MaxValue;
      }
    }

    return (total, newest);
  }

  /// <summary>Sums the sizes of all files beneath a directory, skipping reparse points and unreadable entries.</summary>
  internal static long GetDirectorySize(string path)
  {
    long total = 0;
    try
    {
      foreach (string file in Directory.GetFiles(path))
      {
        if (IsReparsePoint(file))
        {
          continue;
        }

        try
        {
          total += new FileInfo(file).Length;
        }
        catch (Exception ex) when (IsIoOrAccessException(ex))
        {
          continue;
        }
      }

      foreach (string directory in Directory.GetDirectories(path))
      {
        if (IsReparsePoint(directory))
        {
          continue;
        }

        total += GetDirectorySize(directory);
      }
    }
    catch (Exception ex) when (IsIoOrAccessException(ex))
    {
      return total;
    }

    return total;
  }

  private static void WalkEmptyFolders(string directory, DateTime cutoff, List<CleanupItem> items)
  {
    bool isEmptyTree = IsEmptyTree(directory);
    if (isEmptyTree)
    {
      DateTime lastWriteUtc;
      try
      {
        lastWriteUtc = Directory.GetLastWriteTimeUtc(directory);
      }
      catch (Exception ex) when (IsIoOrAccessException(ex))
      {
        return;
      }

      if (lastWriteUtc <= cutoff)
      {
        if (FileInUseProbe.IsDirectoryInUse(directory))
        {
          return;
        }

        string fullPath = Path.GetFullPath(directory);
        string date = lastWriteUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        items.Add(new CleanupItem
        {
          Kind = CleanupItemKind.DeleteDirectory,
          Scope = CleanupScope.Storage,
          Title = fullPath,
          Description = $"Empty folder created {date}; never used.",
          TargetPath = fullPath,
          SizeBytes = 0,
          LastWriteTimeUtc = lastWriteUtc,
          PruneEmptyParents = true,
        });
        return;
      }
    }

    string[] subdirectories;
    try
    {
      subdirectories = Directory.GetDirectories(directory);
    }
    catch (Exception ex) when (IsIoOrAccessException(ex))
    {
      return;
    }

    foreach (string subdirectory in subdirectories)
    {
      if (IsReparsePoint(subdirectory) || IsHiddenOrSystem(subdirectory))
      {
        continue;
      }

      WalkEmptyFolders(subdirectory, cutoff, items);
    }
  }

  private static bool IsHiddenOrSystem(string path)
  {
    try
    {
      FileAttributes attributes = File.GetAttributes(path);
      return (attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0;
    }
    catch (Exception)
    {
      return true;
    }
  }

  private static bool IsEmptyTree(string directory)
  {
    try
    {
      if (Directory.GetFiles(directory).Length > 0)
      {
        return false;
      }

      foreach (string subdirectory in Directory.GetDirectories(directory))
      {
        if (IsReparsePoint(subdirectory))
        {
          return false;
        }

        if (!IsEmptyTree(subdirectory))
        {
          return false;
        }
      }

      return true;
    }
    catch (Exception ex) when (IsIoOrAccessException(ex))
    {
      return false;
    }
  }

  private static bool IsIoOrAccessException(Exception ex)
  {
    return ex is IOException or UnauthorizedAccessException or System.Security.SecurityException;
  }
}

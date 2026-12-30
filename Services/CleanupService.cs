using System.ComponentModel;
using System.Diagnostics;
using SystemMonitor.Interop;
using SystemMonitor.Models;
using Microsoft.Win32;

namespace SystemMonitor.Services;

/// <summary>Executes cleanup items for files, directories and processes.</summary>
public static class CleanupService
{
  private const string ProcessNotRunningMessage = "The process is no longer running.";
  private const string ProcessChangedMessage = "The process has changed since the scan.";
  private const string ChangedItemMessage = "The item changed since the scan.";
  private const string MissingTargetPathMessage = "The item has no target path.";
  private const string RegistryEntryCannotBeCleanedMessage = "The registry entry cannot be cleaned.";

  /// <summary>
  /// Returns true when the process still matches the identity recorded for the item.
  /// A default <see cref="CleanupItem.ProcessStartTimeUtc"/> skips the check.
  /// </summary>
  internal static bool IsSameProcessInstance(CleanupItem item, Process process)
  {
    if (item.ProcessStartTimeUtc == default)
    {
      return true;
    }

    try
    {
      var startTimeUtc = process.StartTime.ToUniversalTime();
      return Math.Abs((startTimeUtc - item.ProcessStartTimeUtc).TotalSeconds) <= 1;
    }
    catch
    {
      return false;
    }
  }

  /// <summary>
  /// Executes the given cleanup items in order, stopping early when the token is cancelled.
  /// Never throws; failures are reported through the returned result.
  /// </summary>
  public static CleanupResult Execute(IReadOnlyList<CleanupItem> items, CancellationToken cancellationToken = default)
  {
    var removed = new List<CleanupItem>();
    var errors = new List<string>();
    long totalFreed = 0;

    foreach (var item in items)
    {
      if (cancellationToken.IsCancellationRequested)
      {
        break;
      }

      try
      {
        if (ExecuteItem(item, out var freedBytes, out var error))
        {
          removed.Add(item);
          totalFreed += freedBytes;
        }
        else
        {
          errors.Add(error ?? $"Could not clean {item.Title}.");
        }
      }
      catch (Exception ex)
      {
        errors.Add($"{item.Title}: {ex.Message}");
      }
    }

    return new CleanupResult { RemovedItems = removed, Errors = errors, FreedBytes = totalFreed };
  }

  /// <summary>Executes a single cleanup item and reports the bytes freed or a user-facing error.</summary>
  internal static bool ExecuteItem(CleanupItem item, out long freedBytes, out string? error)
  {
    freedBytes = 0;
    error = null;

    try
    {
      switch (item.Kind)
      {
        case CleanupItemKind.CollectGarbage:
          return CollectGarbage(out freedBytes, out error);
        case CleanupItemKind.TrimProcess:
          return TrimProcess(item, out freedBytes, out error);
        case CleanupItemKind.CloseProcess:
          return CloseProcess(item, out freedBytes, out error);
        case CleanupItemKind.DeleteFile:
          return DeleteFile(item, out freedBytes, out error);
        case CleanupItemKind.DeleteDirectory:
          return DeleteDirectory(item, out freedBytes, out error);
        case CleanupItemKind.DeleteRegistryKey:
          return DeleteRegistryKeyItem(item, out freedBytes, out error);
        case CleanupItemKind.SetRegistryDword:
          return SetRegistryDwordItem(item, out freedBytes, out error);
        default:
          error = $"Unsupported cleanup item kind {item.Kind}.";
          return false;
      }
    }
    catch (Exception ex)
    {
      freedBytes = 0;
      error = $"{item.Title}: {ex.Message}";
      return false;
    }
  }

  private static bool CollectGarbage(out long freedBytes, out string? error)
  {
    var before = Environment.WorkingSet;
    GC.Collect();
    GC.WaitForPendingFinalizers();
    GC.Collect();
    freedBytes = Math.Max(0, before - Environment.WorkingSet);
    error = null;
    return true;
  }

  private static bool TrimProcess(CleanupItem item, out long freedBytes, out string? error)
  {
    freedBytes = 0;
    error = null;

    Process process;
    try
    {
      if (item.ProcessId <= 0)
      {
        error = ProcessNotRunningMessage;
        return false;
      }

      process = Process.GetProcessById(item.ProcessId);
    }
    catch (ArgumentException)
    {
      error = ProcessNotRunningMessage;
      return false;
    }
    catch (InvalidOperationException)
    {
      error = ProcessNotRunningMessage;
      return false;
    }

    using (process)
    {
      if (!IsSameProcessInstance(item, process))
      {
        error = ProcessChangedMessage;
        return false;
      }

      try
      {
        if (process.HasExited)
        {
          error = ProcessNotRunningMessage;
          return false;
        }

        var before = process.WorkingSet64;

        if (!NativeMethods.EmptyWorkingSet(process.Handle))
        {
          error = $"Windows could not trim the memory of {item.Title}.";
          return false;
        }

        var after = before;
        try
        {
          process.Refresh();
          after = process.WorkingSet64;
        }
        catch
        {
          after = before;
        }

        freedBytes = Math.Max(0, before - after);
        return true;
      }
      catch (Win32Exception ex)
      {
        freedBytes = 0;
        error = $"Could not trim {item.Title}: {ex.Message}.";
        return false;
      }
      catch (NotSupportedException ex)
      {
        freedBytes = 0;
        error = $"Could not trim {item.Title}: {ex.Message}.";
        return false;
      }
    }
  }

  private static bool CloseProcess(CleanupItem item, out long freedBytes, out string? error)
  {
    freedBytes = 0;
    error = null;

    Process process;
    try
    {
      if (item.ProcessId <= 0)
      {
        error = ProcessNotRunningMessage;
        return false;
      }

      process = Process.GetProcessById(item.ProcessId);
    }
    catch (ArgumentException)
    {
      error = ProcessNotRunningMessage;
      return false;
    }
    catch (InvalidOperationException)
    {
      error = ProcessNotRunningMessage;
      return false;
    }

    using (process)
    {
      if (!IsSameProcessInstance(item, process))
      {
        error = ProcessChangedMessage;
        return false;
      }

      try
      {
        if (process.HasExited)
        {
          error = ProcessNotRunningMessage;
          return false;
        }

        if (item.ForceClose)
        {
          process.Kill(entireProcessTree: false);
          process.WaitForExit(2000);

          if (process.HasExited)
          {
            freedBytes = Math.Max(0, item.SizeBytes + item.VramBytes);
            return true;
          }

          error = $"Could not close {item.Title}.";
          return false;
        }

        bool hasWindow;
        try
        {
          hasWindow = process.MainWindowHandle != IntPtr.Zero;
        }
        catch
        {
          hasWindow = false;
        }

        if (hasWindow)
        {
          process.CloseMainWindow();

          var stopwatch = Stopwatch.StartNew();
          while (!process.HasExited && stopwatch.ElapsedMilliseconds < 5000)
          {
            process.WaitForExit(100);
          }

          if (process.HasExited)
          {
            freedBytes = Math.Max(0, item.SizeBytes + item.VramBytes);
            return true;
          }

          error = $"\"{item.Title}\" did not close. Save your work and close it yourself.";
          return false;
        }

        error = $"\"{item.Title}\" has no window to close.";
        return false;
      }
      catch (Win32Exception ex)
      {
        freedBytes = 0;
        error = $"Could not close {item.Title}: {ex.Message}";
        return false;
      }
      catch (InvalidOperationException ex)
      {
        freedBytes = 0;
        error = $"Could not close {item.Title}: {ex.Message}";
        return false;
      }
      catch (NotSupportedException ex)
      {
        freedBytes = 0;
        error = $"Could not close {item.Title}: {ex.Message}";
        return false;
      }
    }
  }

  private static bool DeleteFile(CleanupItem item, out long freedBytes, out string? error)
  {
    freedBytes = 0;
    error = null;

    var path = item.TargetPath;
    if (string.IsNullOrWhiteSpace(path))
    {
      error = MissingTargetPathMessage;
      return false;
    }

    try
    {
      if (!File.Exists(path))
      {
        return true;
      }

      if (item.LastWriteTimeUtc != default &&
          File.GetLastWriteTimeUtc(path) > item.LastWriteTimeUtc.AddSeconds(1))
      {
        error = ChangedItemMessage;
        return false;
      }

      var attributes = File.GetAttributes(path);
      if ((attributes & FileAttributes.ReadOnly) != 0)
      {
        File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
      }

      File.Delete(path);
      freedBytes = Math.Max(0, item.SizeBytes);

      if (!File.Exists(path))
      {
        return true;
      }

      freedBytes = 0;
      error = $"Could not delete {path}.";
      return false;
    }
    catch (Exception ex)
    {
      freedBytes = 0;
      error = $"{item.Title}: {ex.Message}";
      return false;
    }
  }

  private static string? GetNotifyIconChildSegment(string? path)
  {
    var prefix = TrayRegistry.NotifyIconRoot + "\\";
    if (string.IsNullOrWhiteSpace(path) || !path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
    {
      return null;
    }

    var child = path.Substring(prefix.Length);
    if (string.IsNullOrWhiteSpace(child) || child.Contains('\\'))
    {
      return null;
    }

    return child;
  }

  private static bool DeleteRegistryKeyItem(CleanupItem item, out long freedBytes, out string? error)
  {
    freedBytes = 0;
    error = null;

    var child = GetNotifyIconChildSegment(item.RegistryPath);
    if (child == null)
    {
      error = RegistryEntryCannotBeCleanedMessage;
      return false;
    }

    try
    {
      using var root = Registry.CurrentUser.OpenSubKey(TrayRegistry.NotifyIconRoot, writable: true);
      if (root == null)
      {
        return true;
      }

      root.DeleteSubKey(child, throwOnMissingSubKey: false);
      return true;
    }
    catch (Exception ex)
    {
      error = $"{item.Title}: {ex.Message}";
      return false;
    }
  }

  private static bool SetRegistryDwordItem(CleanupItem item, out long freedBytes, out string? error)
  {
    freedBytes = 0;
    error = null;

    var path = item.RegistryPath;
    if (string.IsNullOrWhiteSpace(item.RegistryValueName) || string.IsNullOrWhiteSpace(path))
    {
      error = RegistryEntryCannotBeCleanedMessage;
      return false;
    }

    var isNotifyIcon = GetNotifyIconChildSegment(path) != null;
    var isTrayNotify = string.Equals(path, TrayRegistry.TrayNotifyPath, StringComparison.OrdinalIgnoreCase);
    var isExplorer = string.Equals(path, TrayRegistry.ExplorerPath, StringComparison.OrdinalIgnoreCase);
    if (!isNotifyIcon && !isTrayNotify && !isExplorer)
    {
      error = RegistryEntryCannotBeCleanedMessage;
      return false;
    }

    try
    {
      RegistryKey? key;
      if (isNotifyIcon)
      {
        key = Registry.CurrentUser.OpenSubKey(path, writable: true);
        if (key == null)
        {
          error = ChangedItemMessage;
          return false;
        }
      }
      else
      {
        key = Registry.CurrentUser.CreateSubKey(path);
        if (key == null)
        {
          error = RegistryEntryCannotBeCleanedMessage;
          return false;
        }
      }

      using (key)
      {
        key.SetValue(item.RegistryValueName, item.RegistryValue, RegistryValueKind.DWord);
      }

      return true;
    }
    catch (Exception ex)
    {
      error = $"{item.Title}: {ex.Message}";
      return false;
    }
  }

  private static bool DeleteDirectory(CleanupItem item, out long freedBytes, out string? error)
  {
    freedBytes = 0;
    error = null;

    var path = item.TargetPath;
    if (string.IsNullOrWhiteSpace(path))
    {
      error = MissingTargetPathMessage;
      return false;
    }

    try
    {
      if (!Directory.Exists(path))
      {
        return true;
      }

      if (item.LastWriteTimeUtc != default &&
          GetNewestWriteTimeUtc(path) > item.LastWriteTimeUtc.AddSeconds(1))
      {
        error = ChangedItemMessage;
        return false;
      }

      freedBytes = DeleteDirectoryTree(path, out var firstError);

      if (!Directory.Exists(path))
      {
        if (item.PruneEmptyParents)
        {
          PruneEmptyParents(path);
        }

        return true;
      }

      error = firstError ?? $"Could not delete {path}.";
      return false;
    }
    catch (Exception ex)
    {
      freedBytes = 0;
      error = $"{item.Title}: {ex.Message}";
      return false;
    }
  }

  private static string NormalizeDirectoryPath(string path)
  {
    return path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
  }

  private static string[] GetProtectedRoots()
  {
    var roots = new List<string>();
    var specialFolders = new[]
    {
      Environment.SpecialFolder.UserProfile,
      Environment.SpecialFolder.Desktop,
      Environment.SpecialFolder.CommonDesktopDirectory,
      Environment.SpecialFolder.MyDocuments,
      Environment.SpecialFolder.MyPictures,
      Environment.SpecialFolder.MyMusic,
      Environment.SpecialFolder.MyVideos,
      Environment.SpecialFolder.ApplicationData,
      Environment.SpecialFolder.LocalApplicationData,
      Environment.SpecialFolder.StartMenu,
      Environment.SpecialFolder.CommonStartMenu,
    };

    foreach (var folder in specialFolders)
    {
      try
      {
        var value = Environment.GetFolderPath(folder);
        if (!string.IsNullOrWhiteSpace(value))
        {
          roots.Add(NormalizeDirectoryPath(value));
        }
      }
      catch
      {
        // Ignore folders that cannot be resolved.
      }
    }

    try
    {
      var temp = Path.GetTempPath();
      if (!string.IsNullOrWhiteSpace(temp))
      {
        roots.Add(NormalizeDirectoryPath(temp));
      }
    }
    catch
    {
      // Ignore an unresolvable temp path.
    }

    return roots.ToArray();
  }

  /// <summary>
  /// Removes empty parent directories above <paramref name="path"/> until a non-empty,
  /// protected, reparse-point, hidden/system, or root directory is reached. Never throws.
  /// </summary>
  private static void PruneEmptyParents(string path)
  {
    try
    {
      var protectedRoots = GetProtectedRoots();
      var parent = Path.GetDirectoryName(NormalizeDirectoryPath(path));

      while (!string.IsNullOrEmpty(parent))
      {
        try
        {
          if (Path.GetPathRoot(parent) == parent)
          {
            return;
          }

          var attributes = File.GetAttributes(parent);
          if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System)) != 0)
          {
            return;
          }

          var normalizedParent = NormalizeDirectoryPath(parent);
          if (protectedRoots.Any(root => string.Equals(root, normalizedParent, StringComparison.OrdinalIgnoreCase)))
          {
            return;
          }

          if (Directory.GetFileSystemEntries(parent).Length > 0)
          {
            return;
          }

          Directory.Delete(parent, recursive: false);
        }
        catch
        {
          return;
        }

        parent = Path.GetDirectoryName(NormalizeDirectoryPath(parent));
      }
    }
    catch
    {
      // Pruning is best-effort; the deleted item still counts as removed.
    }
  }

  /// <summary>
  /// Returns the newest last-write time (UTC) of a directory tree without following reparse points.
  /// Unreadable entries yield <see cref="DateTime.MaxValue"/>.
  /// </summary>
  private static DateTime GetNewestWriteTimeUtc(string root)
  {
    try
    {
      if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
      {
        return DateTime.MinValue;
      }
    }
    catch
    {
      return DateTime.MaxValue;
    }

    var newest = DateTime.MinValue;
    var pending = new Stack<string>();
    pending.Push(root);

    while (pending.Count > 0)
    {
      var directory = pending.Pop();
      try
      {
        var directoryWrite = Directory.GetLastWriteTimeUtc(directory);
        if (directoryWrite > newest)
        {
          newest = directoryWrite;
        }

        foreach (var file in Directory.EnumerateFiles(directory))
        {
          try
          {
            var info = new FileInfo(file);
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
            {
              continue;
            }

            if (info.LastWriteTimeUtc > newest)
            {
              newest = info.LastWriteTimeUtc;
            }
          }
          catch
          {
            newest = DateTime.MaxValue;
          }
        }

        foreach (var subdirectory in Directory.EnumerateDirectories(directory))
        {
          try
          {
            if ((File.GetAttributes(subdirectory) & FileAttributes.ReparsePoint) != 0)
            {
              continue;
            }
          }
          catch
          {
            newest = DateTime.MaxValue;
            continue;
          }

          pending.Push(subdirectory);
        }
      }
      catch
      {
        newest = DateTime.MaxValue;
      }
    }

    return newest;
  }

  /// <summary>
  /// Deletes a directory tree without following links, returning the total bytes of deleted files.
  /// The first problem encountered is reported through <paramref name="firstError"/>.
  /// </summary>
  internal static long DeleteDirectoryTree(string root, out string? firstError)
  {
    firstError = null;
    long freed = 0;

    try
    {
      if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
      {
        firstError = $"Skipped a link inside {root}.";
        return 0;
      }
    }
    catch (Exception ex)
    {
      firstError = $"{root}: {ex.Message}";
      return 0;
    }

    var directories = new List<string>();
    var pending = new Stack<string>();
    pending.Push(root);

    while (pending.Count > 0)
    {
      var dir = pending.Pop();
      directories.Add(dir);

      string[] files;
      try
      {
        files = Directory.GetFiles(dir);
      }
      catch (Exception ex)
      {
        firstError ??= $"{dir}: {ex.Message}";
        files = Array.Empty<string>();
      }

      foreach (var file in files)
      {
        try
        {
          var info = new FileInfo(file);
          var attributes = info.Attributes;
          if ((attributes & FileAttributes.ReparsePoint) != 0)
          {
            firstError ??= $"Skipped a link inside {root}.";
            continue;
          }

          var length = info.Length;
          if ((attributes & FileAttributes.ReadOnly) != 0)
          {
            info.Attributes = attributes & ~FileAttributes.ReadOnly;
          }

          info.Delete();
          freed += length;
        }
        catch (Exception ex)
        {
          firstError ??= $"{file}: {ex.Message}";
        }
      }

      string[] subdirectories;
      try
      {
        subdirectories = Directory.GetDirectories(dir);
      }
      catch (Exception ex)
      {
        firstError ??= $"{dir}: {ex.Message}";
        continue;
      }

      foreach (var subdirectory in subdirectories)
      {
        try
        {
          var attributes = File.GetAttributes(subdirectory);
          if ((attributes & FileAttributes.ReparsePoint) != 0)
          {
            firstError ??= $"Skipped a link inside {root}.";
            continue;
          }
        }
        catch (Exception ex)
        {
          firstError ??= $"{subdirectory}: {ex.Message}";
          continue;
        }

        pending.Push(subdirectory);
      }
    }

    for (var i = directories.Count - 1; i >= 0; i--)
    {
      var dir = directories[i];
      try
      {
        Directory.Delete(dir, recursive: false);
      }
      catch (Exception ex)
      {
        firstError ??= $"{dir}: {ex.Message}";
      }
    }

    return freed;
  }
}

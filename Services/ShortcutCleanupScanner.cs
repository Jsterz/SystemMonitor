using System.Runtime.InteropServices;
using SystemMonitor.Models;

namespace SystemMonitor.Services;

/// <summary>Finds shortcut files whose targets no longer exist.</summary>
public static class ShortcutCleanupScanner
{
  /// <summary>
  /// Scans the given roots recursively for <c>*.lnk</c> files whose resolved target no longer exists.
  /// </summary>
  /// <param name="roots">Directories to scan. Missing or unreadable directories are skipped.</param>
  /// <param name="resolveTarget">Resolves a shortcut path to its target path, or null when it cannot be resolved.</param>
  /// <returns>Broken shortcut cleanup items sorted by title using ordinal comparison.</returns>
  public static IReadOnlyList<CleanupItem> Scan(IEnumerable<string> roots, Func<string, string?> resolveTarget)
  {
    ArgumentNullException.ThrowIfNull(roots);
    ArgumentNullException.ThrowIfNull(resolveTarget);

    var items = new List<CleanupItem>();
    var pending = new Stack<string>();

    foreach (var root in roots)
    {
      if (string.IsNullOrWhiteSpace(root))
      {
        continue;
      }

      try
      {
        if (Directory.Exists(root))
        {
          pending.Push(root);
        }
      }
      catch
      {
        // Unreadable or invalid root; skip it.
      }
    }

    while (pending.Count > 0)
    {
      var directory = pending.Pop();

      IEnumerable<string> files;
      try
      {
        files = Directory.EnumerateFiles(directory, "*.lnk", SearchOption.TopDirectoryOnly).ToArray();
      }
      catch
      {
        continue;
      }

      foreach (var file in files)
      {
        try
        {
          if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
          {
            continue;
          }
        }
        catch
        {
          continue;
        }

        string? resolved;
        try
        {
          resolved = resolveTarget(file);
        }
        catch
        {
          resolved = null;
        }

        if (string.IsNullOrWhiteSpace(resolved))
        {
          continue;
        }

        string target;
        try
        {
          target = Environment.ExpandEnvironmentVariables(resolved);
        }
        catch
        {
          continue;
        }

        if (string.IsNullOrWhiteSpace(target))
        {
          continue;
        }

        // Skip shell namespace paths (e.g. "::{GUID}"), which are not filesystem paths.
        if (target.StartsWith("::", StringComparison.Ordinal))
        {
          continue;
        }

        // Skip URIs that are not file paths (e.g. https://, steam://, shell:).
        if (Uri.TryCreate(target, UriKind.Absolute, out var targetUri) && !targetUri.IsFile)
        {
          continue;
        }

        // Resolve relative targets against the shortcut's own folder.
        if (!Path.IsPathRooted(target))
        {
          try
          {
            target = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file) ?? string.Empty, target));
          }
          catch
          {
            continue;
          }
        }

        bool targetExists;
        try
        {
          targetExists = File.Exists(target) || Directory.Exists(target);
        }
        catch
        {
          targetExists = false;
        }

        if (targetExists)
        {
          continue;
        }

        long size = 0;
        DateTime lastWriteTimeUtc = default;
        try
        {
          var info = new FileInfo(file);
          size = info.Length;
          lastWriteTimeUtc = info.LastWriteTimeUtc;
        }
        catch
        {
          size = 0;
          lastWriteTimeUtc = default;
        }

        items.Add(new CleanupItem
        {
          Kind = CleanupItemKind.DeleteFile,
          Scope = CleanupScope.Storage,
          Title = file,
          TargetPath = file,
          SizeBytes = size,
          LastWriteTimeUtc = lastWriteTimeUtc,
          Description = $"Shortcut points to \"{target}\", which no longer exists.",
        });
      }

      IEnumerable<string> subdirectories;
      try
      {
        subdirectories = Directory.EnumerateDirectories(directory).ToArray();
      }
      catch
      {
        continue;
      }

      foreach (var subdirectory in subdirectories)
      {
        try
        {
          if ((File.GetAttributes(subdirectory) & FileAttributes.ReparsePoint) != 0)
          {
            continue;
          }

          pending.Push(subdirectory);
        }
        catch
        {
          // Unreadable subdirectory; skip it.
        }
      }
    }

    items.Sort(static (left, right) => StringComparer.Ordinal.Compare(left.Title, right.Title));
    return items;
  }

  /// <summary>
  /// Resolves the target path of a Windows shortcut file.
  /// </summary>
  /// <param name="shortcutPath">Path to the shortcut file.</param>
  /// <returns>The trimmed target path, or null when the file is missing, unreadable, or has no target.</returns>
  public static string? ResolveTarget(string shortcutPath)
  {
    object? shell = null;
    object? shortcut = null;

    try
    {
      if (string.IsNullOrWhiteSpace(shortcutPath) || !File.Exists(shortcutPath))
      {
        return null;
      }

      var shellType = Type.GetTypeFromProgID("WScript.Shell");
      if (shellType is null)
      {
        return null;
      }

      shell = Activator.CreateInstance(shellType);
      if (shell is null)
      {
        return null;
      }

      dynamic dynamicShell = shell;
      shortcut = dynamicShell.CreateShortcut(shortcutPath);
      dynamic dynamicShortcut = shortcut;
      string? target = dynamicShortcut.TargetPath;
      if (string.IsNullOrWhiteSpace(target))
      {
        return null;
      }

      return target.Trim();
    }
    catch
    {
      return null;
    }
    finally
    {
      ReleaseComObject(shortcut);
      ReleaseComObject(shell);
    }
  }

  private static void ReleaseComObject(object? value)
  {
    if (value is null || !Marshal.IsComObject(value))
    {
      return;
    }

    try
    {
      Marshal.FinalReleaseComObject(value);
    }
    catch
    {
      // Ignore release failures.
    }
  }
}

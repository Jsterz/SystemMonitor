namespace SystemMonitor.Services;

/// <summary>Probes whether files or directory trees are currently in use by another process.</summary>
public static class FileInUseProbe
{
  /// <summary>Returns true when the file exists and cannot be opened for exclusive read access.</summary>
  /// <param name="path">Path of the file to probe.</param>
  /// <returns>True when the file is in use or cannot be inspected; false when it is missing or unlocked.</returns>
  public static bool IsFileInUse(string path)
  {
    try
    {
      using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None, bufferSize: 1);
      return false;
    }
    catch (FileNotFoundException)
    {
      return false;
    }
    catch (DirectoryNotFoundException)
    {
      return false;
    }
    catch (Exception)
    {
      return true;
    }
  }

  /// <summary>Returns true when the directory is missing or any file beneath it is in use or unreadable.</summary>
  /// <param name="path">Path of the directory to probe.</param>
  /// <returns>True when a file is in use or enumeration fails; false when the directory is missing or empty and unlocked.</returns>
  public static bool IsDirectoryInUse(string path)
  {
    try
    {
      if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
      {
        return false;
      }

      var pending = new Stack<string>();
      pending.Push(path);
      while (pending.Count > 0)
      {
        string directory = pending.Pop();
        try
        {
          foreach (string file in Directory.EnumerateFiles(directory))
          {
            if (IsReparsePoint(file))
            {
              continue;
            }

            if (IsFileInUse(file))
            {
              return true;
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
          return true;
        }
      }

      return false;
    }
    catch (Exception)
    {
      return true;
    }
  }

  private static bool IsReparsePoint(string path)
  {
    return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
  }
}

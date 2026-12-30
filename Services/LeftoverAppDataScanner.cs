using Microsoft.Win32;
using System.Diagnostics;
using SystemMonitor.Models;

namespace SystemMonitor.Services;

/// <summary>
/// Finds app-data folders that appear to belong to programs that are no longer installed.
/// </summary>
public static class LeftoverAppDataScanner
{
  /// <summary>Folders last modified more recently than this age are never reported.</summary>
  public static readonly TimeSpan LeftoverMinAge = TimeSpan.FromDays(30);

  private static readonly HashSet<string> ExcludedNames = new(StringComparer.OrdinalIgnoreCase)
  {
    "Microsoft",
    "Packages",
    "Programs",
    "Temp",
    "ConnectedDevicesPlatform",
    "Comms",
    "VirtualStore",
    "History",
    "CrashDumps",
    "PlaceholderTileLogoFolder",
    "Application Data",
    "Local Settings",
    "Recent",
    "Temporary Internet Files",
    "IconCache",
    "D3DSCache",
  };

  private static readonly char[] TokenSeparators = { ' ', '-', '_', '.', '(', ')', ',' };

  /// <summary>Lower-cases a name and keeps only ASCII letters and digits.</summary>
  internal static string NormalizeName(string? name)
  {
    if (string.IsNullOrEmpty(name))
    {
      return "";
    }

    var builder = new System.Text.StringBuilder(name.Length);
    foreach (var character in name)
    {
      if (char.IsAsciiLetterOrDigit(character))
      {
        builder.Append(char.ToLowerInvariant(character));
      }
    }

    return builder.ToString();
  }

  /// <summary>Adds the normalized value and its normalized parts (when at least 3 characters) to a token set.</summary>
  internal static void AddTokens(string? value, ISet<string> tokens)
  {
    if (tokens is null || string.IsNullOrEmpty(value))
    {
      return;
    }

    var normalized = NormalizeName(value);
    if (normalized.Length >= 3)
    {
      tokens.Add(normalized);
    }

    foreach (var part in value.Split(TokenSeparators))
    {
      var normalizedPart = NormalizeName(part);
      if (normalizedPart.Length >= 3)
      {
        tokens.Add(normalizedPart);
      }
    }
  }

  /// <summary>Returns true when a folder name is too short to judge or matches a known installed-program token.</summary>
  internal static bool IsKnownFolder(string folderName, IReadOnlySet<string> tokens)
  {
    var normalized = NormalizeName(folderName);
    if (normalized.Length < 3)
    {
      return true;
    }

    if (tokens is not null && tokens.Contains(normalized))
    {
      return true;
    }

    if (folderName is not null)
    {
      foreach (var part in folderName.Split(TokenSeparators))
      {
        var normalizedPart = NormalizeName(part);
        if (normalizedPart.Length >= 3 && tokens is not null && tokens.Contains(normalizedPart))
        {
          return true;
        }
      }
    }

    return false;
  }

  /// <summary>Collects name tokens for installed programs from the registry uninstall keys.</summary>
  public static HashSet<string> ReadInstalledTokens()
  {
    var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    const string uninstallPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    try
    {
      using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
      ReadUninstallKey(baseKey, uninstallPath, tokens);
    }
    catch
    {
      // Registry access is best effort.
    }

    try
    {
      using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
      ReadUninstallKey(baseKey, uninstallPath, tokens);
    }
    catch
    {
      // Registry access is best effort.
    }

    try
    {
      using var currentUser = Registry.CurrentUser.OpenSubKey(uninstallPath);
      if (currentUser is not null)
      {
        ReadUninstallSubKeys(currentUser, tokens);
      }
    }
    catch
    {
      // Registry access is best effort.
    }

    return tokens;
  }

  /// <summary>Scans app-data roots for old folders that do not match any installed program.</summary>
  public static IReadOnlyList<CleanupItem> Scan(IReadOnlyList<string> appDataRoots, DateTime nowUtc, IReadOnlySet<string> installedTokens)
  {
    var items = new List<CleanupItem>();
    if (appDataRoots is null || installedTokens is null)
    {
      return items;
    }

    var cutoff = nowUtc - LeftoverMinAge;
    var processTokens = ReadProcessTokens();

    foreach (var root in appDataRoots)
    {
      if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
      {
        continue;
      }

      string[] directories;
      try
      {
        directories = Directory.GetDirectories(root);
      }
      catch
      {
        continue;
      }

      foreach (var directory in directories)
      {
        try
        {
          var attributes = File.GetAttributes(directory);
          if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System)) != 0)
          {
            continue;
          }

          var name = Path.GetFileName(directory);
          if (string.IsNullOrEmpty(name) || ExcludedNames.Contains(name))
          {
            continue;
          }

          if (IsKnownFolder(name, installedTokens) || IsKnownFolder(name, processTokens))
          {
            continue;
          }

          var inspection = InspectDirectory(directory);
          if (inspection.NewestWriteUtc > cutoff || inspection.HasInUseFile)
          {
            continue;
          }

          var fullPath = Path.GetFullPath(directory);
          items.Add(new CleanupItem
          {
            Kind = CleanupItemKind.DeleteDirectory,
            Scope = CleanupScope.Storage,
            Title = fullPath,
            TargetPath = fullPath,
            SizeBytes = inspection.SizeBytes,
            LastWriteTimeUtc = inspection.NewestWriteUtc,
            Description = $"App data folder from a program that does not appear to be installed ({name}). Delete only if you no longer use that program.",
          });
        }
        catch
        {
          // Ignore folders that cannot be inspected.
        }
      }
    }

    return items.OrderByDescending(item => item.SizeBytes).ToList();
  }

  private static void ReadUninstallKey(RegistryKey baseKey, string path, ISet<string> tokens)
  {
    try
    {
      using var uninstallKey = baseKey.OpenSubKey(path);
      if (uninstallKey is not null)
      {
        ReadUninstallSubKeys(uninstallKey, tokens);
      }
    }
    catch
    {
      // Missing or unreadable keys are ignored.
    }
  }

  private static void ReadUninstallSubKeys(RegistryKey uninstallKey, ISet<string> tokens)
  {
    string[] subKeyNames;
    try
    {
      subKeyNames = uninstallKey.GetSubKeyNames();
    }
    catch
    {
      return;
    }

    foreach (var subKeyName in subKeyNames)
    {
      try
      {
        using var subKey = uninstallKey.OpenSubKey(subKeyName);
        if (subKey is null)
        {
          continue;
        }

        var displayName = ReadStringValue(subKey, "DisplayName");
        var publisher = ReadStringValue(subKey, "Publisher");
        var installLocation = ReadStringValue(subKey, "InstallLocation");
        var displayIcon = ReadStringValue(subKey, "DisplayIcon");

        AddTokens(displayName, tokens);
        AddTokens(publisher, tokens);
        AddTokens(installLocation, tokens);
        AddTokens(displayIcon, tokens);
        AddTokens(GetLastPathSegment(installLocation), tokens);
        AddTokens(GetIconFileName(displayIcon), tokens);
      }
      catch
      {
        // Unreadable subkeys are ignored.
      }
    }
  }

  private static string? ReadStringValue(RegistryKey key, string valueName)
  {
    try
    {
      return key.GetValue(valueName) as string;
    }
    catch
    {
      return null;
    }
  }

  private static string? GetLastPathSegment(string? path)
  {
    if (string.IsNullOrWhiteSpace(path))
    {
      return null;
    }

    try
    {
      var trimmed = path.Trim().Trim('"').Trim().TrimEnd('\\', '/');
      if (trimmed.Length == 0)
      {
        return null;
      }

      return Path.GetFileName(trimmed);
    }
    catch
    {
      return null;
    }
  }

  private static string? GetIconFileName(string? iconPath)
  {
    if (string.IsNullOrWhiteSpace(iconPath))
    {
      return null;
    }

    try
    {
      var trimmed = iconPath.Trim().Trim('"').Trim();
      var commaIndex = trimmed.LastIndexOf(',');
      if (commaIndex >= 0 && commaIndex < trimmed.Length - 1)
      {
        var suffix = trimmed[(commaIndex + 1)..];
        if (suffix.All(char.IsAsciiDigit))
        {
          trimmed = trimmed[..commaIndex];
        }
      }

      trimmed = trimmed.Trim().Trim('"').Trim();
      if (trimmed.Length == 0)
      {
        return null;
      }

      return Path.GetFileNameWithoutExtension(trimmed);
    }
    catch
    {
      return null;
    }
  }

  private readonly record struct DirectoryInspection(long SizeBytes, DateTime NewestWriteUtc, bool HasInUseFile);

  private static HashSet<string> ReadProcessTokens()
  {
    var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    Process[] processes;
    try
    {
      processes = Process.GetProcesses();
    }
    catch
    {
      return tokens;
    }

    foreach (var process in processes)
    {
      try
      {
        AddTokens(process.ProcessName, tokens);
      }
      catch
      {
        // Process names are best effort.
      }
      finally
      {
        try
        {
          process.Dispose();
        }
        catch
        {
          // Disposal is best effort.
        }
      }
    }

    return tokens;
  }

  private static DirectoryInspection InspectDirectory(string directory)
  {
    long total = 0;
    var newest = DateTime.MinValue;
    var hasInUseFile = false;
    var pending = new Stack<string>();
    pending.Push(directory);

    while (pending.Count > 0)
    {
      var current = pending.Pop();

      if (FileInUseProbe.IsDirectoryHandleInUse(current))
      {
        hasInUseFile = true;
      }

      try
      {
        var currentWriteUtc = Directory.GetLastWriteTimeUtc(current);
        if (currentWriteUtc > newest)
        {
          newest = currentWriteUtc;
        }
      }
      catch
      {
        newest = DateTime.MaxValue;
      }

      string[] files;
      try
      {
        files = Directory.GetFiles(current);
      }
      catch
      {
        newest = DateTime.MaxValue;
        continue;
      }

      foreach (var file in files)
      {
        try
        {
          var attributes = File.GetAttributes(file);
          if ((attributes & FileAttributes.ReparsePoint) != 0)
          {
            continue;
          }

          var info = new FileInfo(file);
          total += info.Length;
          var writeUtc = info.LastWriteTimeUtc;
          if (writeUtc > newest)
          {
            newest = writeUtc;
          }

          if (FileInUseProbe.IsFileInUse(file))
          {
            hasInUseFile = true;
          }
        }
        catch
        {
          newest = DateTime.MaxValue;
        }
      }

      string[] subdirectories;
      try
      {
        subdirectories = Directory.GetDirectories(current);
      }
      catch
      {
        newest = DateTime.MaxValue;
        continue;
      }

      foreach (var subdirectory in subdirectories)
      {
        try
        {
          var attributes = File.GetAttributes(subdirectory);
          if ((attributes & FileAttributes.ReparsePoint) != 0)
          {
            continue;
          }

          pending.Push(subdirectory);
        }
        catch
        {
          newest = DateTime.MaxValue;
        }
      }
    }

    return new DirectoryInspection(total, newest, hasInUseFile);
  }
}

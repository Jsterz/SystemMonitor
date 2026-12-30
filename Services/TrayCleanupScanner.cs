using System.Runtime.InteropServices;
using Microsoft.Win32;
using SystemMonitor.Models;

namespace SystemMonitor.Services;

/// <summary>Finds duplicate, unpromoted and hidden notification-area icon entries that can be cleaned up.</summary>
public static class TrayCleanupScanner
{
  private const string IsPromotedValueName = "IsPromoted";

  // HKEY_CURRENT_USER predefined handle and KEY_READ access mask.
  private const int HkeyCurrentUser = unchecked((int)0x80000001);
  private const int KeyRead = 0x20019;

  /// <summary>
  /// Builds the tray cleanup items for the given entries and settings without touching the registry.
  /// </summary>
  /// <param name="entries">The tray icon entries read from the registry.</param>
  /// <param name="settings">The current global notification-area settings.</param>
  /// <returns>
  /// Deterministic cleanup items: duplicate-entry deletions (sorted by title, then registry path),
  /// promotion items for remaining entries not marked as promoted (sorted the same way),
  /// the hidden-icons chevron item, and the always-show-all-icons item.
  /// </returns>
  public static IReadOnlyList<CleanupItem> Scan(IReadOnlyList<TrayEntry> entries, TraySettings settings)
  {
    ArgumentNullException.ThrowIfNull(entries);
    ArgumentNullException.ThrowIfNull(settings);

    var indexed = new List<(TrayEntry Entry, int Index)>(entries.Count);
    for (var index = 0; index < entries.Count; index++)
    {
      var entry = entries[index];
      if (entry is not null)
      {
        indexed.Add((entry, index));
      }
    }

    var removedIndices = new HashSet<int>();
    var duplicateItems = new List<CleanupItem>();

    var groups = indexed
      .Where(static pair => !string.IsNullOrWhiteSpace(pair.Entry.ExecutablePath))
      .GroupBy(
        static pair => (pair.Entry.ExecutablePath ?? "").Trim().ToLowerInvariant() + "|" + (pair.Entry.InitialTooltip ?? "").Trim().ToLowerInvariant(),
        StringComparer.Ordinal);

    foreach (var group in groups)
    {
      var ordered = group
        .OrderByDescending(static pair => pair.Entry.LastWriteTimeUtc)
        .ThenBy(static pair => pair.Entry.KeyName, StringComparer.Ordinal)
        .ThenBy(static pair => pair.Index)
        .ToList();

      if (ordered.Count < 2)
      {
        continue;
      }

      foreach (var duplicate in ordered.Skip(1))
      {
        removedIndices.Add(duplicate.Index);

        var name = DisplayName(duplicate.Entry);
        duplicateItems.Add(new CleanupItem
        {
          Kind = CleanupItemKind.DeleteRegistryKey,
          Scope = CleanupScope.SystemTray,
          RegistryPath = TrayRegistry.NotifyIconRoot + "\\" + duplicate.Entry.KeyName,
          Title = "Duplicate tray icon entry: " + name,
          Description = $"{name} adds a new tray entry every launch, so older entries pile up in Settings > Personalisation > Taskbar. The newest entry is kept.",
          SizeBytes = 0,
        });
      }
    }

    duplicateItems.Sort(CompareByTitleThenPath);

    var promotionItems = new List<CleanupItem>();
    foreach (var pair in indexed)
    {
      if (removedIndices.Contains(pair.Index))
      {
        continue;
      }

      if (pair.Entry.IsPromoted == true)
      {
        continue;
      }

      var name = DisplayName(pair.Entry);
      promotionItems.Add(new CleanupItem
      {
        Kind = CleanupItemKind.SetRegistryDword,
        Scope = CleanupScope.SystemTray,
        RegistryPath = TrayRegistry.NotifyIconRoot + "\\" + pair.Entry.KeyName,
        RegistryValueName = IsPromotedValueName,
        RegistryValue = 1,
        Title = "Show " + name + " on the taskbar",
        Description = "Marks this tray icon as promoted so Windows shows it directly on the taskbar instead of behind the hidden icons arrow.",
        SizeBytes = 0,
      });
    }

    promotionItems.Sort(CompareByTitleThenPath);

    var result = new List<CleanupItem>(duplicateItems.Count + promotionItems.Count + 2);
    result.AddRange(duplicateItems);
    result.AddRange(promotionItems);

    if (settings.SystemTrayChevronVisibility != 1)
    {
      result.Add(new CleanupItem
      {
        Kind = CleanupItemKind.SetRegistryDword,
        Scope = CleanupScope.SystemTray,
        RegistryPath = TrayRegistry.TrayNotifyPath,
        RegistryValueName = TrayRegistry.ChevronValueName,
        RegistryValue = 1,
        Title = "Keep the hidden icons arrow visible",
        Description = "Turns the hidden icons arrow on the taskbar back on so icons that are not shown directly stay reachable.",
        SizeBytes = 0,
      });
    }

    if (settings.EnableAutoTray != 0)
    {
      result.Add(new CleanupItem
      {
        Kind = CleanupItemKind.SetRegistryDword,
        Scope = CleanupScope.SystemTray,
        RegistryPath = TrayRegistry.ExplorerPath,
        RegistryValueName = TrayRegistry.EnableAutoTrayValueName,
        RegistryValue = 0,
        Title = "Always show all notification area icons",
        Description = "Sets the legacy Always show all icons in the notification area setting so Windows does not move new icons behind the arrow.",
        SizeBytes = 0,
      });
    }

    return result;
  }

  /// <summary>
  /// Reads the current user's tray icon entries and settings from HKCU and builds the cleanup items.
  /// Never throws; any failure returns an empty list.
  /// </summary>
  /// <returns>The tray cleanup items, or an empty list when the registry could not be read.</returns>
  public static IReadOnlyList<CleanupItem> ScanRegistry()
  {
    try
    {
      var entries = new List<TrayEntry>();

      using (var root = Registry.CurrentUser.OpenSubKey(TrayRegistry.NotifyIconRoot))
      {
        if (root is not null)
        {
          foreach (var keyName in root.GetSubKeyNames())
          {
            using var key = root.OpenSubKey(keyName);
            if (key is null)
            {
              continue;
            }

            var executablePath = key.GetValue("ExecutablePath") as string ?? "";
            var initialTooltip = key.GetValue("InitialTooltip") as string ?? "";
            var isPromoted = key.GetValue(IsPromotedValueName) is int promoted ? (bool?)(promoted == 1) : null;

            entries.Add(new TrayEntry
            {
              KeyName = keyName,
              ExecutablePath = executablePath,
              InitialTooltip = initialTooltip,
              IsPromoted = isPromoted,
              LastWriteTimeUtc = GetKeyLastWriteTimeUtc(TrayRegistry.NotifyIconRoot + "\\" + keyName),
            });
          }
        }
      }

      var settings = new TraySettings
      {
        SystemTrayChevronVisibility = ReadDword(TrayRegistry.TrayNotifyPath, TrayRegistry.ChevronValueName),
        EnableAutoTray = ReadDword(TrayRegistry.ExplorerPath, TrayRegistry.EnableAutoTrayValueName),
      };

      return Scan(entries, settings);
    }
    catch
    {
      return Array.Empty<CleanupItem>();
    }
  }

  private static string DisplayName(TrayEntry entry)
  {
    var tooltip = (entry.InitialTooltip ?? "").Trim();
    if (tooltip.Length > 0)
    {
      return tooltip;
    }

    var fileName = "";
    try
    {
      fileName = Path.GetFileNameWithoutExtension(entry.ExecutablePath ?? "").Trim();
    }
    catch
    {
      fileName = "";
    }

    return fileName.Length > 0 ? fileName : entry.KeyName;
  }

  private static int CompareByTitleThenPath(CleanupItem left, CleanupItem right)
  {
    var byTitle = StringComparer.Ordinal.Compare(left.Title, right.Title);
    return byTitle != 0 ? byTitle : StringComparer.Ordinal.Compare(left.RegistryPath ?? "", right.RegistryPath ?? "");
  }

  private static int? ReadDword(string path, string valueName)
  {
    try
    {
      using var key = Registry.CurrentUser.OpenSubKey(path);
      return key?.GetValue(valueName) is int value ? value : null;
    }
    catch
    {
      return null;
    }
  }

  private static DateTime GetKeyLastWriteTimeUtc(string subKey)
  {
    var hKey = IntPtr.Zero;
    if (RegOpenKeyExW(new IntPtr(HkeyCurrentUser), subKey, 0, KeyRead, out hKey) != 0)
    {
      return DateTime.MinValue;
    }

    try
    {
      var result = RegQueryInfoKeyW(
        hKey,
        IntPtr.Zero,
        IntPtr.Zero,
        IntPtr.Zero,
        out _,
        out _,
        out _,
        out _,
        out _,
        out _,
        out _,
        out var lastWriteTime);

      if (result != 0)
      {
        return DateTime.MinValue;
      }

      return DateTime.FromFileTime(lastWriteTime).ToUniversalTime();
    }
    catch
    {
      return DateTime.MinValue;
    }
    finally
    {
      RegCloseKey(hKey);
    }
  }

  [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
  private static extern int RegOpenKeyExW(IntPtr hKey, string lpSubKey, uint ulOptions, int samDesired, out IntPtr phkResult);

  [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
  private static extern int RegQueryInfoKeyW(
    IntPtr hKey,
    IntPtr lpClass,
    IntPtr lpcchClass,
    IntPtr lpReserved,
    out uint lpcSubKeys,
    out uint lpcbMaxSubKeyLen,
    out uint lpcbMaxClassLen,
    out uint lpcValues,
    out uint lpcbMaxValueNameLen,
    out uint lpcbMaxValueLen,
    out uint lpcbSecurityDescriptor,
    out long lpftLastWriteTime);

  [DllImport("advapi32.dll")]
  private static extern int RegCloseKey(IntPtr hKey);
}

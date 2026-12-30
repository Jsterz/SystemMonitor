namespace SystemMonitor.Models;

/// <summary>One notification-area icon entry stored under the current user's NotifyIconSettings key.</summary>
public sealed record TrayEntry
{
  /// <summary>Name of the registry subkey (the entry identifier) under <see cref="TrayRegistry.NotifyIconRoot"/>.</summary>
  public string KeyName { get; init; } = "";

  /// <summary>Executable path stored in the entry's <c>ExecutablePath</c> value; empty when absent.</summary>
  public string ExecutablePath { get; init; } = "";

  /// <summary>Tooltip stored in the entry's <c>InitialTooltip</c> value; empty when absent.</summary>
  public string InitialTooltip { get; init; } = "";

  /// <summary>The entry's <c>IsPromoted</c> DWORD value; true when 1, false when 0, null when the value is absent.</summary>
  public bool? IsPromoted { get; init; } = null;

  /// <summary>Last-write time (UTC) of the entry's registry key; <see cref="DateTime.MinValue"/> when unavailable.</summary>
  public DateTime LastWriteTimeUtc { get; init; } = default;
}

/// <summary>Global notification-area settings read alongside the tray entries.</summary>
public sealed record TraySettings
{
  /// <summary>The <c>SystemTrayChevronVisibility</c> DWORD value under <see cref="TrayRegistry.TrayNotifyPath"/>; null when absent.</summary>
  public int? SystemTrayChevronVisibility { get; init; } = null;

  /// <summary>The <c>EnableAutoTray</c> DWORD value under <see cref="TrayRegistry.ExplorerPath"/>; null when absent.</summary>
  public int? EnableAutoTray { get; init; } = null;
}

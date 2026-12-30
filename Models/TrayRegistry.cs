namespace SystemMonitor.Models;

/// <summary>Registry locations and value names used for system tray cleanup.</summary>
public static class TrayRegistry
{
  /// <summary>HKCU-relative root key storing per-icon notification area settings.</summary>
  public const string NotifyIconRoot = @"Control Panel\NotifyIconSettings";

  /// <summary>HKCU-relative key holding the notification area icon cache.</summary>
  public const string TrayNotifyPath = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\TrayNotify";

  /// <summary>HKCU-relative Explorer settings key holding the hidden icons arrow setting.</summary>
  public const string ExplorerPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer";

  /// <summary>Value name controlling whether the hidden icons chevron is shown.</summary>
  public const string ChevronValueName = "SystemTrayChevronVisibility";

  /// <summary>Value name controlling whether new tray icons are hidden by default.</summary>
  public const string EnableAutoTrayValueName = "EnableAutoTray";
}

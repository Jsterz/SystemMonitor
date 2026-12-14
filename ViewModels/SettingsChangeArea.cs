namespace SystemMonitor.ViewModels;

/// <summary>
/// Which part of the settings changed, raised through
/// <see cref="SettingsViewModel.SettingsChanged"/> so the app can apply
/// only the relevant work instead of the full pipeline. Callers doing a
/// full reconcile raise <see cref="All"/>.
/// </summary>
[Flags]
public enum SettingsChangeArea
{
  None = 0,
  Display = 1,
  Appearance = 2,
  Startup = 4,
  Hotkeys = 8,

  /// <summary>Behaviour settings on the General card, e.g. the update interval.</summary>
  General = 16,

  /// <summary>Aggregate for full applies (load, reset to defaults).</summary>
  All = Display | Appearance | Startup | Hotkeys | General
}

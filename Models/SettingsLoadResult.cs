namespace SystemMonitor.Models;

/// <summary>
/// How a settings load ended. Callers surface the outcome (first run,
/// recovered corrupt file, read failure) without parsing messages.
/// </summary>
public enum SettingsLoadStatus
{
  /// <summary>No settings file existed; defaults were returned.</summary>
  Missing,

  /// <summary>Settings were read and normalized from disk.</summary>
  Loaded,

  /// <summary>The file was unreadable as settings; a backup was attempted and defaults returned.</summary>
  CorruptRecovered,

  /// <summary>The file could not be read at all; defaults were returned and the file was left untouched.</summary>
  Failed
}

/// <summary>
/// Outcome of <c>ISettingsStore.Load</c>: the settings to use (never null)
/// plus how they were obtained and an optional human-readable detail.
/// </summary>
public sealed record SettingsLoadResult(AppSettings Settings, SettingsLoadStatus Status, string? Message = null);

using SystemMonitor.Models;

namespace SystemMonitor.Services;

/// <summary>
/// Settings persistence seam used by the app composition root. The app is
/// deliberately composed by hand in <c>App.OnStartup</c> (several services
/// must be created on the WPF UI thread), so this interface — rather than
/// a DI container — is what keeps persistence substitutable in tests.
/// </summary>
public interface ISettingsStore
{
  bool Exists { get; }

  /// <summary>
  /// Loads the persisted settings, reporting how they were obtained:
  /// <c>Missing</c> (first run, defaults), <c>Loaded</c>,
  /// <c>CorruptRecovered</c> (backup attempted, defaults returned) or
  /// <c>Failed</c> (file unreadable, left untouched, defaults returned).
  /// </summary>
  SettingsLoadResult Load();

  /// <summary>
  /// Writes atomically (temp file, flush, then replace) and returns
  /// <c>IsSaved=false</c> with <c>Error</c> when the write fails. The
  /// in-memory values still apply for this session.
  /// </summary>
  SettingsSaveResult Save(AppSettings settings);
}

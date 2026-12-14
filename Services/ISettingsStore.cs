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

  AppSettings Load();

  /// <summary>Writes atomically; false when the write failed (in-memory values still apply).</summary>
  bool Save(AppSettings settings);
}

namespace SystemMonitor.Models;

/// <summary>
/// Outcome of <c>ISettingsStore.Save</c>. Callers surface the failure
/// message; the in-memory values remain in effect for the session.
/// </summary>
public readonly record struct SettingsSaveResult(bool IsSaved, string? Error = null)
{
  public static SettingsSaveResult Success => new(true, null);

  public static SettingsSaveResult Failure(string error) => new(false, error);
}

namespace SystemMonitor.Models;

/// <summary>
/// Outcome of applying a settings snapshot. A failure means the change was
/// rejected (for example a hotkey Windows refused) and the caller should
/// revert to the previously confirmed values; a warning means the change
/// was applied in memory but something non-fatal failed (for example the
/// settings file could not be written) and should be shown without
/// reverting.
/// </summary>
public readonly record struct SettingsApplyResult(string? Error, string? Warning)
{
  public static SettingsApplyResult Success => new(null, null);

  public static SettingsApplyResult Failure(string error) => new(error, null);

  public static SettingsApplyResult WithWarning(string warning) => new(null, warning);

  public bool IsSuccess => Error is null;
}

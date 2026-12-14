namespace SystemMonitor.Models;

public sealed record MonitorOption(string DeviceName, string DisplayName, bool IsPrimary)
{
  /// <summary>Data-source choice that follows the active presenting application.</summary>
  public static MonitorOption Automatic { get; } =
      new(string.Empty, "Automatic (active game)", false);

  public override string ToString() => DisplayName;
}

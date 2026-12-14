namespace SystemMonitor.ViewModels;

/// <summary>A preset choice for the update-interval dropdown on the General card.</summary>
public sealed record UpdateIntervalOption(int Milliseconds, string Label)
{
  public override string ToString() => Label;
}

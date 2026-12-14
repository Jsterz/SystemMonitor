using SystemMonitor.Models;

namespace SystemMonitor.ViewModels;

/// <summary>
/// A selectable overlay position. The label of the <see cref="OverlayCorner.Custom"/>
/// option is updated at runtime to show the current custom coordinates.
/// </summary>
public sealed class CornerOption : ObservableObject
{
  private string _label;

  public CornerOption(OverlayCorner value, string label)
  {
    Value = value;
    _label = label;
  }

  public OverlayCorner Value { get; }

  public string Label
  {
    get => _label;
    set => SetProperty(ref _label, value);
  }

  public override string ToString() => Label;
}

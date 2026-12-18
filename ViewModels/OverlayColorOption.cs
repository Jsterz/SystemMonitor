using System.Windows.Media;
using SystemMonitor.Models;

namespace SystemMonitor.ViewModels;

/// <summary>
/// One editable overlay colour. The settings window edits these through the
/// colour picker and updates the live preview through the option's brush.
/// </summary>
public sealed class OverlayColorOption : ObservableObject
{
  private string _hex;
  private Brush _brush;
  private bool _isSelected;

  public OverlayColorOption(OverlayColorTarget target, string label, string hex)
  {
    Target = target;
    Label = label;
    _hex = OverlayColors.TryNormalizeHex(hex, out var normalized) ? normalized : OverlayColors.DefaultText;
    DefaultHex = _hex;
    _brush = OverlayColors.CreateBrush(_hex);
  }

  public OverlayColorTarget Target { get; }

  public string Label { get; }

  /// <summary>Optional qualifier shown after the label, such as a temperature threshold.</summary>
  public string? Note { get; init; }

  /// <summary>Colour restored by "Reset this colour".</summary>
  public string DefaultHex { get; }

  public string Hex => _hex;

  /// <summary>Six-digit RGB form for display; the alpha channel is shown as opacity instead.</summary>
  public string DisplayHex => _hex.Length == 9 ? "#" + _hex[3..] : _hex;

  public Brush Brush => _brush;

  /// <summary>True when this option is the one shown in the Editing panel.</summary>
  public bool IsSelected
  {
    get => _isSelected;
    set => SetProperty(ref _isSelected, value);
  }

  public void SetHex(string value)
  {
    if (!OverlayColors.TryNormalizeHex(value, out var normalized) || normalized == _hex)
    {
      return;
    }

    _hex = normalized;
    _brush = OverlayColors.CreateBrush(normalized);
    OnPropertyChanged(nameof(Hex));
    OnPropertyChanged(nameof(DisplayHex));
    OnPropertyChanged(nameof(Brush));
  }
}

public sealed class ColorSwatch
{
  public ColorSwatch(string hex, string? label = null)
  {
    Hex = OverlayColors.TryNormalizeHex(hex, out var normalized) ? normalized : OverlayColors.DefaultText;
    Label = string.IsNullOrWhiteSpace(label) ? Hex : label;
    Brush = OverlayColors.CreateBrush(Hex);
  }

  /// <summary>Normalised hex value applied when this swatch is picked.</summary>
  public string Hex { get; }

  public string Label { get; }

  public Brush Brush { get; }
}

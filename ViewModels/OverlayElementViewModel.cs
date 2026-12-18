using System.Windows;
using System.Windows.Media;
using SystemMonitor.Models;

namespace SystemMonitor.ViewModels;

/// <summary>
/// Rendered style of one overlay element (heading, label, value, chart or
/// bar). Holds the element's own font/style/opacity/size plus the palette or
/// dynamic brush it falls back to when no explicit colour override is set.
/// </summary>
public sealed class OverlayElementViewModel : ObservableObject
{
  private const double DefaultChartWidth = 88;
  private const double DefaultChartHeight = 38;

  private OverlayElementSettings _settings = new();
  private Brush _paletteBrush = Brushes.Transparent;
  private Brush _paletteBackgroundBrush = Brushes.Transparent;
  private Brush? _dynamicBrush;
  private Brush? _secondaryDynamicBrush;
  private Brush? _explicitBrush;
  private Brush? _explicitBackgroundBrush;
  private FontFamily _fontFamily = new(OverlayItemCatalog.DefaultUiFont);
  private double _fontSize = 11;
  private FontWeight _fontWeight = FontWeights.Normal;
  private FontStyle _fontStyle = FontStyles.Normal;
  private TextDecorationCollection? _textDecorations;
  private double _opacity = 1;
  private double _backgroundOpacity = 1;
  private double _size;

  public OverlayElementViewModel(OverlayElementRole role)
  {
    Role = role;
  }

  public OverlayElementRole Role { get; }

  public FontFamily FontFamily => _fontFamily;

  public double FontSize => _fontSize;

  public FontWeight FontWeight => _fontWeight;

  public FontStyle FontStyle => _fontStyle;

  public TextDecorationCollection? TextDecorations => _textDecorations;

  /// <summary>Primary brush with the front/text opacity applied.</summary>
  public Brush Foreground => ApplyOpacity(_explicitBrush ?? _dynamicBrush ?? _paletteBrush, _opacity);

  /// <summary>Background palette brush with the back opacity applied.</summary>
  public Brush BackgroundBrush =>
      ApplyOpacity(_explicitBackgroundBrush ?? _paletteBackgroundBrush, _backgroundOpacity);

  /// <summary>Secondary brush (e.g. temperature value), using the front opacity.</summary>
  public Brush SecondaryForeground =>
      ApplyOpacity(_explicitBrush ?? _secondaryDynamicBrush ?? _dynamicBrush ?? _paletteBrush, _opacity);

  /// <summary>Front/text opacity as a 0..1 multiplier.</summary>
  public double Opacity => _opacity;

  /// <summary>Back (chart panel/bar track) opacity as a 0..1 multiplier.</summary>
  public double BackgroundOpacity => _backgroundOpacity;

  /// <summary>Chart height or bar thickness in pixels, depending on the role.</summary>
  public double Size => _size;

  public double ChartHeight => _size;

  public double ChartWidth => Role == OverlayElementRole.Chart
      ? Math.Round(_size * (DefaultChartWidth / DefaultChartHeight))
      : 0;

  public void ApplySettings(OverlayElementSettings settings)
  {
    _settings = settings.Clone();

    var family = string.IsNullOrWhiteSpace(settings.FontFamily)
        ? OverlayItemCatalog.DefaultUiFont
        : settings.FontFamily;
    _fontFamily = new FontFamily(family);
    _fontSize = settings.FontSize > 0 ? settings.FontSize : OverlayItemCatalog.MinFontSize;
    _fontWeight = settings.Bold ? FontWeights.Bold : FontWeights.Normal;
    _fontStyle = settings.Italic ? FontStyles.Italic : FontStyles.Normal;
    _textDecorations = settings.Underline ? System.Windows.TextDecorations.Underline : null;
    _opacity = Math.Clamp(settings.OpacityPercent / 100.0, 0.0, 1.0);
    var backgroundOpacity = settings.BackgroundOpacityPercent < 0
        ? settings.OpacityPercent
        : settings.BackgroundOpacityPercent;
    _backgroundOpacity = Math.Clamp(backgroundOpacity / 100.0, 0.0, 1.0);
    _size = settings.Size;
    _explicitBrush = string.IsNullOrWhiteSpace(settings.Color)
        ? null
        : OverlayColors.CreateBrush(settings.Color);
    _explicitBackgroundBrush = string.IsNullOrWhiteSpace(settings.BackgroundColor)
        ? null
        : OverlayColors.CreateBrush(settings.BackgroundColor);

    NotifyAll();
  }

  public void SetPaletteBrush(Brush brush)
  {
    _paletteBrush = brush;
    OnPropertyChanged(nameof(Foreground));
    OnPropertyChanged(nameof(SecondaryForeground));
  }

  public void SetPaletteBackgroundBrush(Brush brush)
  {
    _paletteBackgroundBrush = brush;
    OnPropertyChanged(nameof(BackgroundBrush));
  }

  public void SetDynamicBrushes(Brush? primary, Brush? secondary)
  {
    _dynamicBrush = primary;
    _secondaryDynamicBrush = secondary;
    OnPropertyChanged(nameof(Foreground));
    OnPropertyChanged(nameof(SecondaryForeground));
  }

  private void NotifyAll()
  {
    OnPropertyChanged(nameof(FontFamily));
    OnPropertyChanged(nameof(FontSize));
    OnPropertyChanged(nameof(FontWeight));
    OnPropertyChanged(nameof(FontStyle));
    OnPropertyChanged(nameof(TextDecorations));
    OnPropertyChanged(nameof(Foreground));
    OnPropertyChanged(nameof(BackgroundBrush));
    OnPropertyChanged(nameof(SecondaryForeground));
    OnPropertyChanged(nameof(Opacity));
    OnPropertyChanged(nameof(BackgroundOpacity));
    OnPropertyChanged(nameof(Size));
    OnPropertyChanged(nameof(ChartHeight));
    OnPropertyChanged(nameof(ChartWidth));
  }

  /// <summary>Returns a brush whose effective alpha includes the given opacity.</summary>
  private static Brush ApplyOpacity(Brush brush, double opacity)
  {
    opacity = Math.Clamp(opacity, 0.0, 1.0);

    if (opacity >= 1.0)
    {
      return brush;
    }

    if (brush is SolidColorBrush solid)
    {
      var color = solid.Color;
      var alpha = (byte)Math.Round(color.A * opacity, MidpointRounding.AwayFromZero);
      var result = new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B));
      result.Freeze();
      return result;
    }

    var clone = brush.Clone();
    clone.Opacity = Math.Clamp(brush.Opacity * opacity, 0.0, 1.0);
    clone.Freeze();
    return clone;
  }
}

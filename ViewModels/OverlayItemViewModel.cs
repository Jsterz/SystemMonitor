using System.Windows;
using System.Windows.Media;
using SystemMonitor.Models;

namespace SystemMonitor.ViewModels;

/// <summary>
/// One enabled overlay item. Shared by the live overlay window and the
/// Customize preview so the mockup always renders exactly what the overlay
/// shows (order, visibility and per-item font style).
/// </summary>
public sealed class OverlayItemViewModel : ObservableObject
{
  private string _fontFamilyName = OverlayItemCatalog.DefaultUiFont;
  private FontFamily _fontFamily = new(OverlayItemCatalog.DefaultUiFont);
  private double _fontSize = 11;
  private double _barThickness = 6;
  private CornerRadius _barCornerRadius = new(3);
  private double _smallFontSize = 8;
  private double _heroLabelFontSize = 11;
  private double _heroSecondaryValueFontSize = 14;
  private double _heroSecondaryLabelFontSize = 9;
  private FontWeight _fontWeight = FontWeights.Normal;
  private FontStyle _fontStyle = FontStyles.Normal;
  private TextDecorationCollection? _textDecorations;

  private Brush _headingBrush = OverlayColors.CreateBrush(OverlayColors.DefaultHeading);
  private Brush _valueBrush = OverlayColors.CreateBrush(OverlayColors.DefaultText);
  private Brush _secondaryValueBrush = OverlayColors.CreateBrush(OverlayColors.DefaultText);
  private Brush _accentBrush = OverlayColors.CreateBrush(OverlayColors.DefaultAccent);
  private Brush _barBrush = OverlayColors.CreateBrush(OverlayColors.DefaultText);
  private Brush _barTrackBrush = OverlayColors.CreateBrush(OverlayColors.DefaultBarsAndGraph);
  private Brush _panelBrush = OverlayColors.CreateBrush(OverlayColors.DefaultBarsAndGraph);
  private Brush _graphBrush = OverlayColors.CreateBrush(OverlayColors.DefaultGraph);
  private Brush _fpsBrush = OverlayColors.CreateBrush(OverlayColors.DefaultHeading);

  private string _valueText = "--";
  private string _secondaryText = string.Empty;
  private string _subtitleText = string.Empty;
  private double _barValue;
  private bool _hasSecondary;
  private bool _hasSubtitle;
  private string _fpsText = "--";
  private string _averageText = "--";
  private string _lowText = "--";
  private PointCollection _fpsHistoryPoints = new();

  public OverlayItemViewModel(
      OverlayItemDefinition definition,
      OverlayItemSettings settings)
  {
    Definition = definition;
    var normalized = OverlayItemCatalog.Normalize(definition.Id, settings);
    ApplyStyle(normalized, raiseNotifications: false);
  }

  public OverlayItemDefinition Definition { get; }

  public string Id => Definition.Id;

  public OverlayItemPresentation Presentation => Definition.Presentation;

  public string Label => Definition.Label;

  /// <summary>Compact label drawn inside the overlay row (e.g. "CPU TEMP").</summary>
  public string RowLabel => Definition.Id switch
  {
    "fps" => "FPS",
    "cpu" => "CPU",
    "gpu" => "GPU",
    "ram" => "RAM",
    "target" => "TARGET",
    "cpu.temp" => "CPU TEMP",
    "cpu.clock" => "CPU CLOCK",
    "fan" => "FAN",
    "gpu.temp" => "GPU TEMP",
    "gpu.clock" => "GPU CLOCK",
    "gpu.vram" => "VRAM",
    "gpu.vramtemp" => "VRAM TEMP",
    "gpu.fan" => "GPU FAN",
    "gpu2.usage" => "GPU 2",
    "gpu2.temp" => "GPU 2 TEMP",
    "gpu2.clock" => "GPU 2 CLOCK",
    "gpu2.vram" => "GPU 2 VRAM",
    "gpu2.fan" => "GPU 2 FAN",
    _ => Definition.Label.ToUpperInvariant()
  };

  public string BarColorTarget => Definition.Id switch
  {
    "cpu" => nameof(OverlayColorTarget.CpuBar),
    "gpu" or "gpu.vram" or "gpu2.usage" or "gpu2.vram" => nameof(OverlayColorTarget.GpuBar),
    "ram" => nameof(OverlayColorTarget.RamBar),
    _ => nameof(OverlayColorTarget.Text)
  };

  public string LabelColorTarget => nameof(OverlayColorTarget.Heading);

  /// <summary>Vertical gap below every row; identical for all presentations so rows line up.</summary>
  public const double RowSpacing = 6;

  public Thickness ItemMargin => new(0, 0, 0, RowSpacing);

  public string FontFamilyName => _fontFamilyName;

  public FontFamily FontFamily => _fontFamily;

  public double FontSize => _fontSize;

  public double BarThickness => _barThickness;

  public CornerRadius BarCornerRadius => _barCornerRadius;

  public double SmallFontSize => _smallFontSize;

  public double HeroLabelFontSize => _heroLabelFontSize;

  public double HeroSecondaryValueFontSize => _heroSecondaryValueFontSize;

  public double HeroSecondaryLabelFontSize => _heroSecondaryLabelFontSize;

  public FontWeight FontWeight => _fontWeight;

  public FontStyle FontStyle => _fontStyle;

  public TextDecorationCollection? TextDecorations => _textDecorations;

  public Brush HeadingBrush => _headingBrush;

  public Brush ValueBrush => _valueBrush;

  public Brush SecondaryValueBrush => _secondaryValueBrush;

  public Brush AccentBrush => _accentBrush;

  public Brush BarBrush => _barBrush;

  public Brush BarTrackBrush => _barTrackBrush;

  public Brush PanelBrush => _panelBrush;

  public Brush GraphBrush => _graphBrush;

  public Brush FpsBrush => _fpsBrush;

  public string ValueText
  {
    get => _valueText;
    private set => SetProperty(ref _valueText, value);
  }

  public string SecondaryText
  {
    get => _secondaryText;
    private set => SetProperty(ref _secondaryText, value);
  }

  public string SubtitleText
  {
    get => _subtitleText;
    private set => SetProperty(ref _subtitleText, value);
  }

  public double BarValue
  {
    get => _barValue;
    private set => SetProperty(ref _barValue, Math.Clamp(value, 0, 100));
  }

  public bool HasSecondary
  {
    get => _hasSecondary;
    private set
    {
      if (SetProperty(ref _hasSecondary, value))
      {
        OnPropertyChanged(nameof(SecondaryVisibility));
      }
    }
  }

  public bool HasSubtitle
  {
    get => _hasSubtitle;
    private set
    {
      if (SetProperty(ref _hasSubtitle, value))
      {
        OnPropertyChanged(nameof(SubtitleVisibility));
      }
    }
  }

  public Visibility SecondaryVisibility => HasSecondary ? Visibility.Visible : Visibility.Collapsed;

  public Visibility SubtitleVisibility => HasSubtitle ? Visibility.Visible : Visibility.Collapsed;

  public string FpsText
  {
    get => _fpsText;
    private set => SetProperty(ref _fpsText, value);
  }

  public string AverageText
  {
    get => _averageText;
    private set => SetProperty(ref _averageText, value);
  }

  public string LowText
  {
    get => _lowText;
    private set => SetProperty(ref _lowText, value);
  }

  public PointCollection FpsHistoryPoints
  {
    get => _fpsHistoryPoints;
    private set => SetProperty(ref _fpsHistoryPoints, value);
  }

  public void ApplyStyle(OverlayItemSettings settings, bool raiseNotifications = true)
  {
    var normalized = OverlayItemCatalog.Normalize(Definition.Id, settings);

    _fontFamilyName = OverlayItemCatalog.NormalizeFontFamily(normalized.FontFamily, Definition);
    _fontFamily = new FontFamily(_fontFamilyName);
    _fontSize = OverlayItemCatalog.NormalizeFontSize(normalized.FontSize, Definition);
    _barThickness = OverlayItemCatalog.NormalizeBarThickness(normalized.BarThickness, Definition);
    _barCornerRadius = new CornerRadius(_barThickness / 2);
    _smallFontSize = Math.Max(6, Math.Round(_fontSize * 0.72));
    _heroLabelFontSize = Math.Max(8, Math.Round(_fontSize * 0.26));
    _heroSecondaryValueFontSize = Math.Max(9, Math.Round(_fontSize * 0.33));
    _heroSecondaryLabelFontSize = Math.Max(7, Math.Round(_fontSize * 0.21));
    _fontWeight = settings.Bold ? FontWeights.Bold : FontWeights.Normal;
    _fontStyle = settings.Italic ? FontStyles.Italic : FontStyles.Normal;
    _textDecorations = settings.Underline ? System.Windows.TextDecorations.Underline : null;

    if (!raiseNotifications)
    {
      return;
    }

    OnPropertyChanged(nameof(FontFamilyName));
    OnPropertyChanged(nameof(FontFamily));
    OnPropertyChanged(nameof(FontSize));
    OnPropertyChanged(nameof(BarThickness));
    OnPropertyChanged(nameof(BarCornerRadius));
    OnPropertyChanged(nameof(SmallFontSize));
    OnPropertyChanged(nameof(HeroLabelFontSize));
    OnPropertyChanged(nameof(HeroSecondaryValueFontSize));
    OnPropertyChanged(nameof(HeroSecondaryLabelFontSize));
    OnPropertyChanged(nameof(FontWeight));
    OnPropertyChanged(nameof(FontStyle));
    OnPropertyChanged(nameof(TextDecorations));
  }

  public void ApplyPalette(
      Brush heading,
      Brush value,
      Brush accent,
      Brush cpuBar,
      Brush gpuBar,
      Brush ramBar,
      Brush graph,
      Brush panel,
      Brush barTrack)
  {
    _headingBrush = heading;
    _valueBrush = value;
    _secondaryValueBrush = value;
    _accentBrush = accent;
    _graphBrush = graph;
    _panelBrush = panel;
    _barTrackBrush = barTrack;
    _barBrush = Definition.Id switch
    {
      "cpu" => cpuBar,
      "gpu" or "gpu.vram" or "gpu2.usage" or "gpu2.vram" => gpuBar,
      "ram" => ramBar,
      _ => value
    };

    OnPropertyChanged(nameof(HeadingBrush));
    OnPropertyChanged(nameof(ValueBrush));
    OnPropertyChanged(nameof(SecondaryValueBrush));
    OnPropertyChanged(nameof(AccentBrush));
    OnPropertyChanged(nameof(BarBrush));
    OnPropertyChanged(nameof(BarTrackBrush));
    OnPropertyChanged(nameof(PanelBrush));
    OnPropertyChanged(nameof(GraphBrush));
  }

  public void SetBarRow(
      string subtitle,
      string value,
      string? secondary,
      Brush secondaryBrush,
      double barValue)
  {
    SubtitleText = subtitle;
    HasSubtitle = !string.IsNullOrWhiteSpace(subtitle);
    ValueText = value;
    SecondaryText = secondary ?? string.Empty;
    HasSecondary = !string.IsNullOrWhiteSpace(secondary);
    _secondaryValueBrush = secondaryBrush;
    OnPropertyChanged(nameof(SecondaryValueBrush));
    BarValue = barValue;
  }

  public void SetValue(string value, string? secondary, Brush? primaryBrush, Brush? secondaryBrush)
  {
    ValueText = value;
    SecondaryText = secondary ?? string.Empty;
    HasSecondary = !string.IsNullOrWhiteSpace(secondary);

    if (primaryBrush is not null)
    {
      _valueBrush = primaryBrush;
      OnPropertyChanged(nameof(ValueBrush));
    }

    if (secondaryBrush is not null)
    {
      _secondaryValueBrush = secondaryBrush;
      OnPropertyChanged(nameof(SecondaryValueBrush));
    }
  }

  public void ResetValueBrush(Brush brush)
  {
    _valueBrush = brush;
    _secondaryValueBrush = brush;
    OnPropertyChanged(nameof(ValueBrush));
    OnPropertyChanged(nameof(SecondaryValueBrush));
  }

  public void SetSecondaryBrush(Brush brush)
  {
    _secondaryValueBrush = brush;
    OnPropertyChanged(nameof(SecondaryValueBrush));
  }

  public void SetFps(
      string fps,
      string average,
      string low,
      PointCollection historyPoints,
      Brush fpsBrush)
  {
    FpsText = fps;
    AverageText = average;
    LowText = low;
    FpsHistoryPoints = historyPoints;
    _fpsBrush = fpsBrush;
    OnPropertyChanged(nameof(FpsBrush));
  }
}

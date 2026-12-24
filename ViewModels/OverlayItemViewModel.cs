using System.Windows;
using System.Windows.Media;
using SystemMonitor.Models;

namespace SystemMonitor.ViewModels;

/// <summary>
/// One enabled overlay item. Shared by the live overlay window and the
/// Customize preview so the mockup always renders exactly what the overlay
/// shows (order, visibility and per-element font/colour styles).
/// </summary>
public sealed class OverlayItemViewModel : ObservableObject
{
  private Brush _barBrush = OverlayColors.CreateBrush(OverlayColors.DefaultText);
  private Brush _panelBrush = OverlayColors.CreateBrush(OverlayColors.DefaultBarsAndGraph);
  private Brush _barTrackBrush = OverlayColors.CreateBrush(OverlayColors.DefaultBarsAndGraph);

  private string? _valueText = string.Empty;
  private string? _secondaryText = string.Empty;
  private string? _subtitleText = string.Empty;
  private double _barValue;
  private bool _hasValue;
  private bool _hasSecondary;
  private bool _hasSubtitle;
  private string? _fpsText = string.Empty;
  private string? _averageText = string.Empty;
  private string? _lowText = string.Empty;
  private bool _hasAverage;
  private bool _hasLow;
  private PointCollection _fpsHistoryPoints = new();

  public OverlayItemViewModel(
      OverlayItemDefinition definition,
      OverlayItemSettings settings)
  {
    Definition = definition;

    Heading = new OverlayElementViewModel(OverlayElementRole.Heading);
    LabelElement = new OverlayElementViewModel(OverlayElementRole.Label);
    Value = new OverlayElementViewModel(OverlayElementRole.Value);
    Chart = new OverlayElementViewModel(OverlayElementRole.Chart);
    Bar = new OverlayElementViewModel(OverlayElementRole.Bar);

    ApplyDefaultPalette();
    var normalized = OverlayItemCatalog.Normalize(definition.Id, settings);
    ApplyStyle(normalized, raiseNotifications: false);
  }

  public OverlayItemDefinition Definition { get; }

  public string Id => Definition.Id;

  public OverlayItemPresentation Presentation => Definition.Presentation;

  public string Label => Definition.Label;

  public OverlayElementViewModel Heading { get; }

  public OverlayElementViewModel LabelElement { get; }

  public OverlayElementViewModel Value { get; }

  public OverlayElementViewModel Chart { get; }

  public OverlayElementViewModel Bar { get; }

  /// <summary>Compact label drawn inside the overlay row (e.g. "CPU TEMP").</summary>
  public string DefaultRowLabel => Definition.Id switch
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
    "gpu2.vram" => "VRAM 2",
    "gpu2.fan" => "GPU 2 FAN",
    _ => Definition.Label.ToUpperInvariant()
  };

  private string? _rowLabelOverride;

  /// <summary>
  /// Row label, optionally overridden (e.g. "GPU 1" when a second GPU is
  /// present so the generic GPU rows pair clearly with "GPU 2").
  /// </summary>
  public string RowLabel => _rowLabelOverride ?? DefaultRowLabel;

  public void SetRowLabelOverride(string? label) =>
      SetProperty(ref _rowLabelOverride, label, nameof(RowLabel));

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

  public Brush PanelBrush => _panelBrush;

  public Brush BarTrackBrush => _barTrackBrush;

  public string? ValueText
  {
    get => _valueText;
    private set
    {
      var cleaned = NormalizeDisplay(value);
      if (SetProperty(ref _valueText, cleaned))
      {
        HasValue = cleaned.Length > 0;
      }
    }
  }

  public string? SecondaryText
  {
    get => _secondaryText;
    private set
    {
      // A null secondary value means "not applicable" (for example RAM has
      // no temperature); keep that row's separator hidden. An empty or
      // missing value is still rendered as "-" so the row keeps its shape.
      var cleaned = value is null ? string.Empty : NormalizeDisplay(value);
      if (SetProperty(ref _secondaryText, cleaned))
      {
        HasSecondary = cleaned.Length > 0;
      }
    }
  }

  public string? SubtitleText
  {
    get => _subtitleText;
    private set
    {
      // A null subtitle means "not applicable"; an empty/missing value is
      // rendered as "-" so every bar row keeps the mockup's two-line shape.
      var cleaned = value is null ? string.Empty : NormalizeDisplay(value);
      if (SetProperty(ref _subtitleText, cleaned))
      {
        HasSubtitle = cleaned.Length > 0;
      }
    }
  }

  /// <summary>True when the item's primary value is available and should be shown.</summary>
  public bool HasValue
  {
    get => _hasValue;
    private set
    {
      if (SetProperty(ref _hasValue, value))
      {
        OnPropertyChanged(nameof(ItemVisibility));
      }
    }
  }

  /// <summary>Hides items whose value is unavailable instead of showing placeholder dashes.</summary>
  public Visibility ItemVisibility => HasValue ? Visibility.Visible : Visibility.Collapsed;

  /// <summary>True when the FPS average is available and should be shown.</summary>
  public bool HasAverage
  {
    get => _hasAverage;
    private set
    {
      if (SetProperty(ref _hasAverage, value))
      {
        OnPropertyChanged(nameof(AverageVisibility));
      }
    }
  }

  public Visibility AverageVisibility => HasAverage ? Visibility.Visible : Visibility.Collapsed;

  /// <summary>True when the FPS 1% low is available and should be shown.</summary>
  public bool HasLow
  {
    get => _hasLow;
    private set
    {
      if (SetProperty(ref _hasLow, value))
      {
        OnPropertyChanged(nameof(LowVisibility));
      }
    }
  }

  public Visibility LowVisibility => HasLow ? Visibility.Visible : Visibility.Collapsed;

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

  public string? FpsText
  {
    get => _fpsText;
    private set
    {
      var cleaned = NormalizeDisplay(value);
      if (SetProperty(ref _fpsText, cleaned))
      {
        HasValue = cleaned.Length > 0;
      }
    }
  }

  public string? AverageText
  {
    get => _averageText;
    private set
    {
      var cleaned = NormalizeDisplay(value);
      if (SetProperty(ref _averageText, cleaned))
      {
        HasAverage = cleaned.Length > 0;
      }
    }
  }

  public string? LowText
  {
    get => _lowText;
    private set
    {
      var cleaned = NormalizeDisplay(value);
      if (SetProperty(ref _lowText, cleaned))
      {
        HasLow = cleaned.Length > 0;
      }
    }
  }

  /// <summary>
  /// Treats an empty value or the legacy "--" placeholder as "no data" and
  /// renders it as "-" so every enabled row keeps the mockup's layout
  /// instead of collapsing. A real "0" is preserved as "0".
  /// </summary>
  private static string NormalizeDisplay(string? text)
  {
    if (string.IsNullOrWhiteSpace(text))
    {
      return "-";
    }

    var trimmed = text.Trim();
    return trimmed == "--" ? "-" : trimmed;
  }

  public PointCollection FpsHistoryPoints
  {
    get => _fpsHistoryPoints;
    private set => SetProperty(ref _fpsHistoryPoints, value);
  }

  public void ApplyStyle(OverlayItemSettings settings, bool raiseNotifications = true)
  {
    var normalized = OverlayItemCatalog.Normalize(Definition.Id, settings);

    Heading.ApplySettings(normalized.GetElement(OverlayElementRole.Heading)
        ?? OverlayItemCatalog.CreateDefaultElement(Definition, OverlayElementRole.Heading));
    LabelElement.ApplySettings(normalized.GetElement(OverlayElementRole.Label)
        ?? OverlayItemCatalog.CreateDefaultElement(Definition, OverlayElementRole.Label));
    Value.ApplySettings(normalized.GetElement(OverlayElementRole.Value)
        ?? OverlayItemCatalog.CreateDefaultElement(Definition, OverlayElementRole.Value));
    Chart.ApplySettings(normalized.GetElement(OverlayElementRole.Chart)
        ?? OverlayItemCatalog.CreateDefaultElement(Definition, OverlayElementRole.Chart));
    Bar.ApplySettings(normalized.GetElement(OverlayElementRole.Bar)
        ?? OverlayItemCatalog.CreateDefaultElement(Definition, OverlayElementRole.Bar));
  }

  private void ApplyDefaultPalette()
  {
    var heading = OverlayColors.CreateBrush(OverlayColors.DefaultHeading);
    var value = OverlayColors.CreateBrush(OverlayColors.DefaultText);
    var graph = OverlayColors.CreateBrush(OverlayColors.DefaultGraph);
    var accent = OverlayColors.CreateBrush(OverlayColors.DefaultAccent);
    var panel = OverlayColors.CreateBrush(OverlayColors.DefaultBarsAndGraph);
    _panelBrush = panel;
    _barTrackBrush = panel;

    Heading.SetPaletteBrush(Definition.Id == "fps" ? accent : heading);
    LabelElement.SetPaletteBrush(heading);
    Value.SetPaletteBrush(value);
    Chart.SetPaletteBrush(graph);
    Chart.SetPaletteBackgroundBrush(panel);
    Bar.SetPaletteBrush(value);
    Bar.SetPaletteBackgroundBrush(panel);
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
    _barBrush = Definition.Id switch
    {
      "cpu" => cpuBar,
      "gpu" or "gpu.vram" or "gpu2.usage" or "gpu2.vram" => gpuBar,
      "ram" => ramBar,
      _ => value
    };
    _panelBrush = panel;
    _barTrackBrush = barTrack;

    Heading.SetPaletteBrush(Definition.Id == "fps" ? accent : heading);
    LabelElement.SetPaletteBrush(heading);
    Value.SetPaletteBrush(value);
    Chart.SetPaletteBrush(graph);
    Chart.SetPaletteBackgroundBrush(panel);
    Bar.SetPaletteBrush(_barBrush);
    Bar.SetPaletteBackgroundBrush(barTrack);

    OnPropertyChanged(nameof(PanelBrush));
    OnPropertyChanged(nameof(BarTrackBrush));
  }

  public void SetBarRow(
      string? subtitle,
      string? value,
      string? secondary,
      Brush secondaryBrush,
      double barValue)
  {
    // Keep nulls distinct from empty strings: null means "not applicable"
    // (hidden), while an empty/missing value is rendered as "-".
    SubtitleText = subtitle;
    ValueText = value;
    SecondaryText = secondary;
    Value.SetDynamicBrushes(null, secondaryBrush);
    BarValue = barValue;
  }

  public void SetValue(string? value, string? secondary, Brush? primaryBrush, Brush? secondaryBrush)
  {
    ValueText = value;
    SecondaryText = secondary;
    Value.SetDynamicBrushes(primaryBrush, secondaryBrush);
  }

  public void ResetValueBrush(Brush brush)
  {
    Value.SetPaletteBrush(brush);
    Value.SetDynamicBrushes(null, null);
  }

  public void SetSecondaryBrush(Brush brush)
  {
    Value.SetDynamicBrushes(null, brush);
  }

  public void SetFps(
      string? fps,
      string? average,
      string? low,
      PointCollection historyPoints,
      Brush fpsBrush)
  {
    FpsText = fps;
    AverageText = average;
    LowText = low;
    FpsHistoryPoints = historyPoints;
    Heading.SetDynamicBrushes(fpsBrush, null);
  }
}

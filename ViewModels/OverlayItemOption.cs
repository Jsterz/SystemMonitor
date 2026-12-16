using SystemMonitor.Models;

namespace SystemMonitor.ViewModels;

/// <summary>
/// Editable UI state for one catalogue item in the Customize page: whether
/// it is shown and its per-item font style.
/// </summary>
public sealed class OverlayItemOption : ObservableObject
{
  private bool _enabled;
  private string _fontFamily;
  private int _fontSize;
  private bool _bold;
  private bool _italic;
  private bool _underline;
  private bool _isSelected;
  private bool _suppressChanged;

  public OverlayItemOption(OverlayItemDefinition definition)
  {
    Definition = definition;
    var defaults = OverlayItemCatalog.CreateDefault(definition);
    _enabled = defaults.Enabled;
    _fontFamily = defaults.FontFamily;
    _fontSize = defaults.FontSize;
    _bold = defaults.Bold;
    _italic = defaults.Italic;
    _underline = defaults.Underline;
  }

  public OverlayItemDefinition Definition { get; }

  public string Id => Definition.Id;

  public string Label => Definition.Label;

  public string Group => Definition.Group;

  public bool Enabled
  {
    get => _enabled;
    set
    {
      if (SetProperty(ref _enabled, value))
      {
        RaiseChanged();
      }
    }
  }

  public string FontFamily
  {
    get => _fontFamily;
    set
    {
      var normalized = OverlayItemCatalog.NormalizeFontFamily(value, Definition);
      if (SetProperty(ref _fontFamily, normalized))
      {
        RaiseChanged();
      }
    }
  }

  public int FontSize
  {
    get => _fontSize;
    set
    {
      var normalized = OverlayItemCatalog.NormalizeFontSize(value, Definition);
      if (SetProperty(ref _fontSize, normalized))
      {
        RaiseChanged();
      }
    }
  }

  public bool Bold
  {
    get => _bold;
    set
    {
      if (SetProperty(ref _bold, value))
      {
        RaiseChanged();
      }
    }
  }

  public bool Italic
  {
    get => _italic;
    set
    {
      if (SetProperty(ref _italic, value))
      {
        RaiseChanged();
      }
    }
  }

  public bool Underline
  {
    get => _underline;
    set
    {
      if (SetProperty(ref _underline, value))
      {
        RaiseChanged();
      }
    }
  }

  public bool IsSelected
  {
    get => _isSelected;
    set => SetProperty(ref _isSelected, value);
  }

  public event EventHandler? Changed;

  public OverlayItemSettings ToSettings() => new()
  {
    Enabled = Enabled,
    FontFamily = FontFamily,
    FontSize = FontSize,
    Bold = Bold,
    Italic = Italic,
    Underline = Underline
  };

  public void Load(OverlayItemSettings settings)
  {
    _suppressChanged = true;
    try
    {
      var normalized = OverlayItemCatalog.Normalize(Definition.Id, settings);
      Enabled = normalized.Enabled;
      FontFamily = normalized.FontFamily;
      FontSize = normalized.FontSize;
      Bold = normalized.Bold;
      Italic = normalized.Italic;
      Underline = normalized.Underline;
    }
    finally
    {
      _suppressChanged = false;
    }
  }

  public void ResetStyle()
  {
    var defaults = OverlayItemCatalog.CreateDefault(Definition);
    _suppressChanged = true;
    try
    {
      FontFamily = defaults.FontFamily;
      FontSize = defaults.FontSize;
      Bold = defaults.Bold;
      Italic = defaults.Italic;
      Underline = defaults.Underline;
    }
    finally
    {
      _suppressChanged = false;
    }
  }

  private void RaiseChanged()
  {
    if (!_suppressChanged)
    {
      Changed?.Invoke(this, EventArgs.Empty);
    }
  }
}

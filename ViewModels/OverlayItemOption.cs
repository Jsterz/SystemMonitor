using SystemMonitor.Models;

namespace SystemMonitor.ViewModels;

/// <summary>
/// Editable UI state for one catalogue item in the Customize page: whether
/// it is shown, its legacy base style and the per-element styles edited by
/// clicking the mockup (heading, label, value, chart, bar).
/// </summary>
public sealed class OverlayItemOption : ObservableObject
{
  private bool _enabled;
  private string _fontFamily;
  private int _fontSize;
  private bool _bold;
  private bool _italic;
  private bool _underline;
  private int _barThickness;
  private bool _isSelected;
  private bool _isColorTarget;
  private OverlayColorTarget? _colorTarget;
  private bool _suppressChanged;
  private readonly Dictionary<OverlayElementRole, OverlayElementSettings> _elements = new();

  public OverlayItemOption(OverlayItemDefinition definition)
  {
    Definition = definition;
    _label = definition.Label;
    var defaults = OverlayItemCatalog.CreateDefault(definition);
    _enabled = defaults.Enabled;
    _fontFamily = defaults.FontFamily;
    _fontSize = defaults.FontSize;
    _bold = defaults.Bold;
    _italic = defaults.Italic;
    _underline = defaults.Underline;
    _barThickness = defaults.BarThickness;

    foreach (var role in OverlayItemCatalog.RolesFor(definition.Presentation))
    {
      _elements[role] = defaults.GetElement(role)?.Clone()
          ?? OverlayItemCatalog.CreateDefaultElement(definition, role);
    }
  }

  public OverlayItemDefinition Definition { get; }

  public bool IsColorTarget => _isColorTarget;

  public OverlayColorTarget? ColorTarget => _colorTarget;

  /// <summary>
  /// Runtime availability against the current hardware capabilities. Not a
  /// saved setting: unavailable items keep their enabled/style state and order.
  /// </summary>
  public bool IsAvailable { get; private set; } = true;

  /// <summary>
  /// Updates runtime availability without raising <see cref="Changed"/>.
  /// Colour-target options always stay available.
  /// </summary>
  public void SetAvailable(bool available)
  {
    if (_isColorTarget || IsAvailable == available)
    {
      return;
    }

    IsAvailable = available;
    OnPropertyChanged(nameof(IsAvailable));
  }

  public static OverlayItemOption CreateColorTarget(OverlayColorTarget target)
  {
    var option = new OverlayItemOption(new OverlayItemDefinition(
        $"color.{target}",
        target.ToString(),
        "Colors",
        OverlayItemPresentation.TextRow,
        true,
        OverlayItemCatalog.DefaultUiFont,
        11));
    option._isColorTarget = true;
    option._colorTarget = target;
    return option;
  }

  public string Id => Definition.Id;

  /// <summary>Static catalogue label, without any runtime GPU bracket.</summary>
  public string DefaultLabel => Definition.Label;

  private string _label;

  /// <summary>
  /// Label shown in the overlay-items checklist. GPU items append the detected
  /// GPU model in brackets (e.g. "GPU 2 usage (iGPU)") so it is clear which
  /// physical GPU each row refers to.
  /// </summary>
  public string Label
  {
    get => _label;
    private set => SetProperty(ref _label, value);
  }

  public void SetLabel(string? label)
  {
    Label = string.IsNullOrWhiteSpace(label) ? Definition.Label : label;
  }

  public string Group => Definition.Group;

  public IReadOnlyList<OverlayElementRole> ElementRoles =>
      OverlayItemCatalog.RolesFor(Definition.Presentation);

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

  /// <summary>True when this item draws a progress bar, so the editor shows the bar controls.</summary>
  public bool IsBar => Definition.Presentation == OverlayItemPresentation.BarRow;

  public int BarThickness
  {
    get => _barThickness;
    set
    {
      var normalized = OverlayItemCatalog.NormalizeBarThickness(value, Definition);
      if (SetProperty(ref _barThickness, normalized))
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

  public OverlayElementSettings? GetElement(OverlayElementRole role) =>
      _elements.TryGetValue(role, out var element) ? element : null;

  /// <summary>Edits one element's style, normalizes it and raises Changed once.</summary>
  public void UpdateElement(OverlayElementRole role, Action<OverlayElementSettings> update)
  {
    if (!_elements.TryGetValue(role, out var existing))
    {
      return;
    }

    update(existing);

    var normalized = OverlayItemCatalog.Normalize(Definition.Id, ToSettings());
    foreach (var itemRole in ElementRoles)
    {
      var element = normalized.GetElement(itemRole);
      if (element is not null)
      {
        _elements[itemRole] = element.Clone();
      }
    }

    RaiseChanged();
  }

  public void ResetElement(OverlayElementRole role)
  {
    if (!_elements.ContainsKey(role))
    {
      return;
    }

    var defaults = OverlayItemCatalog.CreateDefault(Definition);
    _elements[role] = defaults.GetElement(role)?.Clone()
        ?? OverlayItemCatalog.CreateDefaultElement(Definition, role);
    RaiseChanged();
  }

  public event EventHandler? Changed;

  public OverlayItemSettings ToSettings() => new()
  {
    Enabled = Enabled,
    FontFamily = FontFamily,
    FontSize = FontSize,
    Bold = Bold,
    Italic = Italic,
    Underline = Underline,
    BarThickness = BarThickness,
    Elements = _elements.ToDictionary(
        pair => pair.Key.ToString(),
        pair => pair.Value.Clone(),
        StringComparer.OrdinalIgnoreCase)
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
      BarThickness = normalized.BarThickness;

      _elements.Clear();
      foreach (var role in ElementRoles)
      {
        var element = normalized.GetElement(role);
        _elements[role] = element?.Clone()
            ?? OverlayItemCatalog.CreateDefaultElement(Definition, role);
      }
    }
    finally
    {
      _suppressChanged = false;
    }
  }

  public void ResetStyle()
  {
    var defaults = OverlayItemCatalog.CreateDefault(Definition);
    _fontFamily = defaults.FontFamily;
    _fontSize = defaults.FontSize;
    _bold = defaults.Bold;
    _italic = defaults.Italic;
    _underline = defaults.Underline;
    _barThickness = defaults.BarThickness;

    _elements.Clear();
    foreach (var role in ElementRoles)
    {
      _elements[role] = defaults.GetElement(role)?.Clone()
          ?? OverlayItemCatalog.CreateDefaultElement(Definition, role);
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

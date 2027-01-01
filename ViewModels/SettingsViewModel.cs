using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using SystemMonitor.Models;
using SystemMonitor.Services;

namespace SystemMonitor.ViewModels;

public enum SettingsSaveState
{
  Saved,
  Saving,
  NotSaved
}

public sealed class SettingsViewModel : ObservableObject
{
  private MonitorOption? _selectedMonitor;
  private MonitorOption? _selectedDataMonitor;
  private CornerOption _selectedCorner;
  private CornerOption _customCorner;
  private int _customX = -1;
  private int _customY = -1;
  private bool _customPositionSet;

  // Carried through ToSettings so unrelated UI edits do not reset a saved
  // polling interval; the public property above is the UI entry point.
  private int _updateIntervalMs = 1000;
  private double _opacityPercent = 100;
  private int _scalePercent = 100;
  private int _borderThickness = 1;
  private bool _showOverlayOnStart = true;
  private bool _hideOverlayOnHover = true;
  private int _hideOverlayFadeAwayMs;
  private int _hideOverlayReappearDelayMs;
  private bool _startWithWindows;
  private bool _startMinimized;
  private bool _minimizeOnClose;
  private uint _hotkeyModifiers = HotkeyDefaults.Modifiers;
  private uint _hotkeyVirtualKey = HotkeyDefaults.VirtualKey;
  private uint _monitorHotkeyModifiers = HotkeyDefaults.MonitorSwitchModifiers;
  private uint _monitorHotkeyVirtualKey = HotkeyDefaults.MonitorSwitchVirtualKey;
  private uint _positionHotkeyModifiers = HotkeyDefaults.PositionSwitchModifiers;
  private uint _positionHotkeyVirtualKey = HotkeyDefaults.PositionSwitchVirtualKey;

  // Device names the dropdowns should reconcile against: set from the
  // authoritative settings on load/restore, and kept in sync by the
  // selection setters so a refresh (or the async cold-start fill) can
  // recover the intended screen when the bound selection is temporarily
  // null because the monitor list had not been enumerated yet.
  private string _requestedMonitorDeviceName = string.Empty;
  private string _requestedDataMonitorDeviceName = string.Empty;

  private string? _noticeMessage;
  private string? _saveErrorMessage;
  private SettingsSaveState _saveState = SettingsSaveState.Saved;
  private string _hardwareStatus = "Starting hardware sensors…";
  private string _fpsStatus = "Starting FPS capture…";
  private string _cpuLiveText = "CPU  --";
  private string _gpuLiveText = "GPU  --";
  private string _ramLiveText = string.Empty;
  private string _fpsLiveText = string.Empty;
  private string _targetLiveText = string.Empty;
  private string _cpuClockLiveText = string.Empty;
  private string _frameTimeLiveText = string.Empty;
  private string _pointOnePercentLowLiveText = string.Empty;
  private string _gpuClockLiveText = string.Empty;
  private string _gpuVramLiveText = string.Empty;
  private string _gpuVramTempLiveText = string.Empty;
  private string _gpuFanLiveText = string.Empty;
  private string _ramSpeedLiveText = "--";
  private string _fanLiveText = string.Empty;
  private bool _hasSecondGpu;
  private string _secondGpuUsageLiveText = string.Empty;
  private string _secondGpuTempLiveText = string.Empty;
  private string _secondGpuClockLiveText = string.Empty;
  private string _secondGpuVramLiveText = string.Empty;
  private string _secondGpuFanLiveText = string.Empty;
  private string _cpuModelLiveText = "--";
  private string _gpuModelLiveText = "--";
  private string _secondGpuNameLiveText = "--";
  private string _ramSpecLiveText = "--";
  private string _firstGpuLabel = "GPU";
  private string _firstGpuUsageLiveText = string.Empty;
  private string _firstGpuTempLiveText = string.Empty;
  private string _firstGpuClockLiveText = string.Empty;
  private string _firstGpuVramLiveText = string.Empty;
  private string _firstGpuPowerLiveText = string.Empty;
  private string _firstGpuFanLiveText = string.Empty;
  private string _cpuSensorNotice = string.Empty;
  private bool _hasCpuSensorNotice;
  private bool _hasFpsRow;
  private bool _hasRamRow;
  private bool _hasTargetRow;
  private bool _hasCpuClockRow;
  private bool _hasFrameTimeRow;
  private bool _hasPointOnePercentLowRow;
  private bool _hasFanRow;
  private bool _hasFirstGpu;
  private bool _hasFirstGpuSummary;
  private bool _hasFirstGpuMemory;
  private bool _hasFirstGpuUsage;
  private bool _hasFirstGpuTemp;
  private bool _hasFirstGpuClock;
  private bool _hasFirstGpuVram;
  private bool _hasFirstGpuPower;
  private bool _hasFirstGpuFan;
  private bool _hasSecondGpuSummary;
  private bool _hasSecondGpuMemory;
  private bool _hasSecondGpuUsage;
  private bool _hasSecondGpuTemp;
  private bool _hasSecondGpuClock;
  private bool _hasSecondGpuVram;
  private bool _hasSecondGpuFan;
  private string _osSpecLiveText = "--";
  private string _systemModelLiveText = "--";
  private string _baseBoardLiveText = "--";
  private string _biosSpecLiveText = "--";
  private string? _lastSpecOs;
  private string? _lastSpecSystem;
  private string? _lastSpecBaseBoard;
  private string? _lastSpecBios;
  private string? _lastSpecCpu;
  private string? _lastSpecGpu;
  private string? _lastSpecSecondGpu;
  private string? _lastSpecRam;
  private OverlayColors _colors = new();
  private OverlayColorOption? _selectedColorOption;
  private OverlayItemOption? _selectedOverlayItem;
  private OverlayElementRole? _selectedElementRole;
  private readonly OverlayViewModel _preview = new();
  private IReadOnlySet<string>? _availableOverlayItems;
  private bool _loadingOverlayItems;
  private bool _suppressColorUpdates;
  private bool _refreshingMonitors;
  private int _applySuspensionCount;
  private bool _isApplyingStartupSetting;
  private bool _pawnIoInstalled;
  private Version? _pawnIoVersion;
  private bool _pawnIoBusy;
  private string? _pawnIoMessage;

  public SettingsViewModel(AppSettings settings, bool isElevated)
  {
    IsElevated = isElevated;
    Corners = new ObservableCollection<CornerOption>
    {
      new(OverlayCorner.TopLeft, "Top left"),
      new(OverlayCorner.TopCenter, "Top center"),
      new(OverlayCorner.TopRight, "Top right"),
      new(OverlayCorner.MiddleLeft, "Middle left"),
      new(OverlayCorner.Center, "Center"),
      new(OverlayCorner.MiddleRight, "Middle right"),
      new(OverlayCorner.BottomLeft, "Bottom left"),
      new(OverlayCorner.BottomCenter, "Bottom center"),
      new(OverlayCorner.BottomRight, "Bottom right"),
      new(OverlayCorner.Custom, "Custom")
    };
    _customCorner = Corners[^1];
    _selectedCorner = Corners[0];
    var colorOptions = new List<OverlayColorOption>
    {
      new(OverlayColorTarget.Background, "Background", OverlayColors.DefaultBackground),
      new(OverlayColorTarget.Border, "Border", OverlayColors.DefaultBorder),
      new(OverlayColorTarget.Heading, "Labels and header", OverlayColors.DefaultHeading),
      new(OverlayColorTarget.Text, "Values", OverlayColors.DefaultText),
      new(OverlayColorTarget.Accent, "FPS accent", OverlayColors.DefaultAccent),
      new(OverlayColorTarget.Graph, "FPS graph", OverlayColors.DefaultGraph),
      new(OverlayColorTarget.CpuBar, "CPU bar", OverlayColors.DefaultCpuBar),
      new(OverlayColorTarget.GpuBar, "GPU bar", OverlayColors.DefaultGpuBar),
      new(OverlayColorTarget.RamBar, "RAM bar", OverlayColors.DefaultRamBar),
      new(OverlayColorTarget.BarsAndGraph, "Bar and graph track", OverlayColors.DefaultBarsAndGraph),
      new(OverlayColorTarget.Warm, "Warm", OverlayColors.DefaultWarm) { Note = "above 72 °C" },
      new(OverlayColorTarget.Hot, "Hot", OverlayColors.DefaultHot) { Note = "above 85 °C" }
    };
    ColorOptions = colorOptions;

    // General palette offered by the colour picker window. Transparent is a
    // separate picker action, not a colour chip.
    Swatches = new List<ColorSwatch>
    {
      new("#FFFFFF"),
      new("#808080"),
      new("#000000"),
      new("#FF0000"),
      new("#FFA500"),
      new("#FFFF00"),
      new("#00FF00"),
      new("#00FFFF"),
      new("#0000FF"),
      new("#800080"),
      new("#FF00FF")
    };

    foreach (var option in ColorOptions)
    {
      option.PropertyChanged += OnColorOptionChanged;
    }

    _selectedColorOption = ColorOptions[0];
    _selectedColorOption.IsSelected = true;

    foreach (var definition in OverlayItemCatalog.Definitions)
    {
      var option = new OverlayItemOption(definition);
      option.Changed += OnOverlayItemChanged;
      OverlayItems.Add(option);
    }

    foreach (var target in new[]
    {
      OverlayColorTarget.Background,
      OverlayColorTarget.Border,
      OverlayColorTarget.Warm,
      OverlayColorTarget.Hot
    })
    {
      var option = OverlayItemOption.CreateColorTarget(target);
      option.Changed += OnOverlayItemChanged;
      OverlayItems.Add(option);
    }

    // Background, border, warm and hot are edited by clicking the mockup
    // (see PreviewOverlay_MouseLeftButtonDown); no separate chip list.

    _selectedOverlayItem = OverlayItems.FirstOrDefault(o => o.Enabled) ?? OverlayItems.FirstOrDefault();
    if (_selectedOverlayItem is not null)
    {
      _selectedOverlayItem.IsSelected = true;
      if (_selectedOverlayItem is { IsColorTarget: false } initialItem &&
          initialItem.ElementRoles.Count > 0)
      {
        _selectedElementRole = initialItem.ElementRoles[0];
      }
    }

    _preview.LoadSample();

    RefreshMonitors();
    LoadFrom(settings);
  }

  public ObservableCollection<OverlayItemOption> OverlayItems { get; } = new();

  public IReadOnlyList<string> FontFamilies => OverlayItemCatalog.FontFamilies;

  public IReadOnlyList<int> FontSizes => OverlayItemCatalog.FontSizes;

  public ObservableCollection<OverlayItemViewModel> PreviewItems => _preview.Items;

  public OverlayItemOption? SelectedOverlayItem
  {
    get => _selectedOverlayItem;
    set
    {
      if (value is { IsAvailable: false })
      {
        value = FirstAvailableOverlayItem() ?? value;
      }

      var previous = _selectedOverlayItem;
      if (!SetProperty(ref _selectedOverlayItem, value))
      {
        return;
      }

      if (previous is not null)
      {
        previous.IsSelected = false;
      }

      if (value is not null)
      {
        value.IsSelected = true;
      }

      if (value is { IsColorTarget: true, ColorTarget: { } target })
      {
        SelectedColorOption = ColorOptions.FirstOrDefault(o => o.Target == target);
      }

      _selectedElementRole = null;
      if (value is { IsColorTarget: false } selectedItem && selectedItem.ElementRoles.Count > 0)
      {
        _selectedElementRole = selectedItem.ElementRoles[0];
      }

      OnPropertyChanged(nameof(SelectedItemHasText));
      OnPropertyChanged(nameof(SelectedItemIsBar));
      OnPropertyChanged(nameof(SelectedItemIsColor));
      OnPropertyChanged(nameof(SelectedItemBarThickness));
      OnPropertyChanged(nameof(SelectedItemBarThicknessText));
      NotifyEditorChanged();
    }
  }

  /// <summary>True when the selected item renders text, so the text-style editor applies.</summary>
  public bool SelectedItemHasText => SelectedOverlayItem is { IsBar: false, IsColorTarget: false };

  public bool SelectedItemIsColor => SelectedOverlayItem is { IsColorTarget: true };

  /// <summary>True when the selected item renders a progress bar.</summary>
  public bool SelectedItemIsBar => SelectedOverlayItem is { IsBar: true };

  public int SelectedItemBarThickness
  {
    get => SelectedOverlayItem?.BarThickness ?? OverlayItemCatalog.MinBarThickness;
    set
    {
      if (SelectedOverlayItem is null || SelectedOverlayItem.BarThickness == value)
      {
        return;
      }

      SelectedOverlayItem.BarThickness = value;
      OnPropertyChanged(nameof(SelectedItemBarThickness));
      OnPropertyChanged(nameof(SelectedItemBarThicknessText));
    }
  }

  public string SelectedItemBarThicknessText => $"{SelectedItemBarThickness} px";

  public void ResetSelectedItemBar()
  {
    if (SelectedOverlayItem is null)
    {
      return;
    }

    SelectedOverlayItem.BarThickness = SelectedOverlayItem.Definition.DefaultBarThickness;
    OnPropertyChanged(nameof(SelectedItemBarThickness));
    OnPropertyChanged(nameof(SelectedItemBarThicknessText));
  }

  /// <summary>The element currently being edited in the Customize card, if any.</summary>
  public OverlayElementRole? SelectedElementRole => _selectedElementRole;

  private OverlayItemOption? SelectedElementItem =>
      SelectedOverlayItem is { IsColorTarget: false } option ? option : null;

  private OverlayElementRole? ActiveElementRole =>
      SelectedElementItem is { } option &&
      _selectedElementRole is { } role &&
      option.GetElement(role) is not null
          ? role
          : null;

  private OverlayElementSettings? SelectedElementSettings =>
      SelectedElementItem is { } option && ActiveElementRole is { } role
          ? option.GetElement(role)
          : null;

  /// <summary>True while an overlay element (heading, label, value, chart or bar) is selected.</summary>
  public bool IsElementSelection => ActiveElementRole is not null;

  /// <summary>True while the global Background/Border/Warm/Hot colour is selected.</summary>
  public bool IsColorTargetSelection => SelectedOverlayItem is { IsColorTarget: true };

  public bool SelectedElementHasText =>
      ActiveElementRole is OverlayElementRole.Heading or OverlayElementRole.Label or OverlayElementRole.Value;

  public bool SelectedElementHasSize =>
      ActiveElementRole is OverlayElementRole.Chart or OverlayElementRole.Bar;

  /// <summary>Chart and bar elements have both a front and a background colour.</summary>
  public bool SelectedElementHasBackgroundColor =>
      ActiveElementRole is OverlayElementRole.Chart or OverlayElementRole.Bar;

  public string SelectedElementFrontColorLabel => ActiveElementRole switch
  {
    OverlayElementRole.Chart => "Front (graph)",
    OverlayElementRole.Bar => "Front (value)",
    _ => "Colour"
  };

  public string SelectedElementBackColorLabel =>
      ActiveElementRole == OverlayElementRole.Chart ? "Back (chart)" : "Back (track)";

  public string SelectedEditorTitle
  {
    get
    {
      if (ActiveElementRole is { } role && SelectedOverlayItem is { } item)
      {
        return $"{item.Label} ({role.ToString().ToLowerInvariant()})";
      }

      if (IsColorTargetSelection)
      {
        return SelectedColorOption?.Label ?? SelectedOverlayItem?.Label ?? "Colour";
      }

      return "Select an item";
    }
  }

  public string SelectedEditorDescription
  {
    get
    {
      if (IsElementSelection)
      {
        return ActiveElementRole switch
        {
          OverlayElementRole.Chart => "Chart size, front and back colours, and opacity. Click a colour square to change it.",
          OverlayElementRole.Bar => "Bar thickness, front and back colours, and opacity. Click a colour square to change it.",
          _ => "Font, size, style, colour and opacity. Click the colour square to change it."
        };
      }

      return IsColorTargetSelection
          ? "Colour and opacity."
          : "Click an element in the mockup to customise it.";
    }
  }

  public string SelectedElementFontFamily
  {
    get => SelectedElementSettings?.FontFamily ?? OverlayItemCatalog.DefaultUiFont;
    set
    {
      if (SelectedElementSettings is null || string.IsNullOrWhiteSpace(value))
      {
        return;
      }

      UpdateSelectedElement(element => element.FontFamily = value);
    }
  }

  public int SelectedElementFontSize
  {
    get => SelectedElementSettings?.FontSize ?? OverlayItemCatalog.MinFontSize;
    set
    {
      if (SelectedElementSettings is null)
      {
        return;
      }

      UpdateSelectedElement(element => element.FontSize = value);
    }
  }

  public bool SelectedElementBold
  {
    get => SelectedElementSettings?.Bold ?? false;
    set
    {
      if (SelectedElementSettings is null)
      {
        return;
      }

      UpdateSelectedElement(element => element.Bold = value);
    }
  }

  public bool SelectedElementItalic
  {
    get => SelectedElementSettings?.Italic ?? false;
    set
    {
      if (SelectedElementSettings is null)
      {
        return;
      }

      UpdateSelectedElement(element => element.Italic = value);
    }
  }

  public bool SelectedElementUnderline
  {
    get => SelectedElementSettings?.Underline ?? false;
    set
    {
      if (SelectedElementSettings is null)
      {
        return;
      }

      UpdateSelectedElement(element => element.Underline = value);
    }
  }

  public int SelectedElementSizeMin => ActiveElementRole switch
  {
    OverlayElementRole.Chart => OverlayItemCatalog.MinChartHeight,
    OverlayElementRole.Bar => OverlayItemCatalog.MinBarThickness,
    _ => 0
  };

  public int SelectedElementSizeMax => ActiveElementRole switch
  {
    OverlayElementRole.Chart => OverlayItemCatalog.MaxChartHeight,
    OverlayElementRole.Bar => OverlayItemCatalog.MaxBarThickness,
    _ => 1
  };

  public string SelectedElementSizeLabel =>
      ActiveElementRole == OverlayElementRole.Chart ? "Height" : "Thickness";

  public int SelectedElementSize
  {
    get => SelectedElementSettings?.Size ?? 0;
    set
    {
      if (SelectedElementSettings is null)
      {
        return;
      }

      UpdateSelectedElement(element => element.Size = value);
    }
  }

  public string SelectedElementSizeText => $"{SelectedElementSize} px";

  public string SelectedElementColorHex
  {
    get
    {
      if (SelectedElementItem is not { } option || ActiveElementRole is not { } role)
      {
        return string.Empty;
      }

      return ToRgbHex(EffectiveElementColorHex(option, role));
    }
  }

  public Brush SelectedElementColorBrush =>
      SelectedElementItem is { } option && ActiveElementRole is { } role
          ? OverlayColors.CreateBrush(EffectiveElementColorHex(option, role))
          : Brushes.Transparent;

  /// <summary>Effective background colour hex (chart panel or bar track).</summary>
  public string SelectedElementBackColorHex
  {
    get
    {
      if (SelectedElementItem is not { } option || ActiveElementRole is not { } role ||
          !SelectedElementHasBackgroundColor)
      {
        return string.Empty;
      }

      return ToRgbHex(EffectiveElementBackgroundColorHex(option, role));
    }
  }

  public Brush SelectedElementBackColorBrush =>
      SelectedElementItem is { } option && ActiveElementRole is { } role &&
      SelectedElementHasBackgroundColor
          ? OverlayColors.CreateBrush(EffectiveElementBackgroundColorHex(option, role))
          : Brushes.Transparent;

  /// <summary>
  /// Opacity of the front colour only (0% = fully transparent, 100% = solid).
  /// </summary>
  public int SelectedElementOpacityPercent
  {
    get => SelectedElementSettings?.OpacityPercent ?? 100;
    set
    {
      if (SelectedElementSettings is null)
      {
        return;
      }

      UpdateSelectedElement(element => element.OpacityPercent = value);
    }
  }

  public string SelectedElementOpacityText => $"{SelectedElementOpacityPercent}%";

  /// <summary>
  /// Opacity of the back colour (chart panel or bar track), independent of
  /// the front/text opacity.
  /// </summary>
  public int SelectedElementBackOpacityPercent
  {
    get
    {
      var settings = SelectedElementSettings;
      if (settings is null)
      {
        return 100;
      }

      return settings.BackgroundOpacityPercent < 0
          ? settings.OpacityPercent
          : settings.BackgroundOpacityPercent;
    }
    set
    {
      if (SelectedElementSettings is null)
      {
        return;
      }

      UpdateSelectedElement(element => element.BackgroundOpacityPercent = value);
    }
  }

  public string SelectedElementBackOpacityText => $"{SelectedElementBackOpacityPercent}%";

  /// <summary>Selects a specific element of an overlay item for editing.</summary>
  public void SelectOverlayElement(string itemId, OverlayElementRole role)
  {
    var option = OverlayItems.FirstOrDefault(o => o.Id == itemId);
    if (option is null || option.IsColorTarget || option.GetElement(role) is null)
    {
      return;
    }

    if (!ReferenceEquals(SelectedOverlayItem, option))
    {
      SelectedOverlayItem = option;
    }

    if (_selectedElementRole != role)
    {
      _selectedElementRole = role;
      NotifyEditorChanged();
    }
  }

  public void ResetSelectedElement()
  {
    if (SelectedElementItem is not { } item || ActiveElementRole is not { } role)
    {
      return;
    }

    item.ResetElement(role);
    NotifyEditorChanged();
  }

  private void UpdateSelectedElement(Action<OverlayElementSettings> update)
  {
    if (SelectedElementItem is not { } item || ActiveElementRole is not { } role)
    {
      return;
    }

    item.UpdateElement(role, update);
    NotifyEditorChanged();
  }

  private static string ToRgbHex(string? hex)
  {
    if (OverlayColors.TryNormalizeHex(hex, out var normalized))
    {
      if (normalized.Length == 9 && normalized[1] == '0' && normalized[2] == '0')
      {
        return "Transparent";
      }

      return "#" + normalized[^6..];
    }

    return hex ?? string.Empty;
  }

  private string EffectiveElementColorHex(OverlayItemOption option, OverlayElementRole role)
  {
    var element = option.GetElement(role);
    if (element is not null &&
        !string.IsNullOrWhiteSpace(element.Color) &&
        OverlayColors.TryNormalizeHex(element.Color, out var explicitHex))
    {
      return explicitHex;
    }

    var target = DefaultElementColorTarget(option.Id, role);
    var colorOption = ColorOptions.FirstOrDefault(o => o.Target == target);
    return colorOption?.Hex ?? OverlayColors.DefaultText;
  }

  private string EffectiveElementBackgroundColorHex(OverlayItemOption option, OverlayElementRole role)
  {
    var element = option.GetElement(role);
    if (element is not null &&
        !string.IsNullOrWhiteSpace(element.BackgroundColor) &&
        OverlayColors.TryNormalizeHex(element.BackgroundColor, out var explicitHex))
    {
      return explicitHex;
    }

    var colorOption = ColorOptions.FirstOrDefault(o => o.Target == OverlayColorTarget.BarsAndGraph);
    return colorOption?.Hex ?? OverlayColors.DefaultBarsAndGraph;
  }

  private static OverlayColorTarget DefaultElementColorTarget(string itemId, OverlayElementRole role) =>
      role switch
      {
        OverlayElementRole.Heading when itemId == "fps" => OverlayColorTarget.Accent,
        OverlayElementRole.Heading or OverlayElementRole.Label => OverlayColorTarget.Heading,
        OverlayElementRole.Chart => OverlayColorTarget.Graph,
        OverlayElementRole.Bar => itemId switch
        {
          "cpu" => OverlayColorTarget.CpuBar,
          "gpu" or "gpu.vram" or "gpu2.usage" or "gpu2.vram" => OverlayColorTarget.GpuBar,
          "ram" => OverlayColorTarget.RamBar,
          _ => OverlayColorTarget.Text
        },
        _ => OverlayColorTarget.Text
      };

  private void NotifyEditorChanged()
  {
    OnPropertyChanged(nameof(SelectedElementRole));
    OnPropertyChanged(nameof(IsElementSelection));
    OnPropertyChanged(nameof(IsColorTargetSelection));
    OnPropertyChanged(nameof(SelectedElementHasText));
    OnPropertyChanged(nameof(SelectedElementHasSize));
    OnPropertyChanged(nameof(SelectedElementHasBackgroundColor));
    OnPropertyChanged(nameof(SelectedElementFrontColorLabel));
    OnPropertyChanged(nameof(SelectedElementBackColorLabel));
    OnPropertyChanged(nameof(SelectedEditorTitle));
    OnPropertyChanged(nameof(SelectedEditorDescription));
    OnPropertyChanged(nameof(SelectedElementFontFamily));
    OnPropertyChanged(nameof(SelectedElementFontSize));
    OnPropertyChanged(nameof(SelectedElementBold));
    OnPropertyChanged(nameof(SelectedElementItalic));
    OnPropertyChanged(nameof(SelectedElementUnderline));
    OnPropertyChanged(nameof(SelectedElementSizeMin));
    OnPropertyChanged(nameof(SelectedElementSizeMax));
    OnPropertyChanged(nameof(SelectedElementSizeLabel));
    OnPropertyChanged(nameof(SelectedElementSize));
    OnPropertyChanged(nameof(SelectedElementSizeText));
    OnPropertyChanged(nameof(SelectedElementColorHex));
    OnPropertyChanged(nameof(SelectedElementColorBrush));
    OnPropertyChanged(nameof(SelectedElementBackColorHex));
    OnPropertyChanged(nameof(SelectedElementBackColorBrush));
    OnPropertyChanged(nameof(SelectedElementOpacityPercent));
    OnPropertyChanged(nameof(SelectedElementOpacityText));
    OnPropertyChanged(nameof(SelectedElementBackOpacityPercent));
    OnPropertyChanged(nameof(SelectedElementBackOpacityText));
    OnPropertyChanged(nameof(SelectedColorLabel));
    OnPropertyChanged(nameof(SelectedColorBrush));
    OnPropertyChanged(nameof(SelectedColorDisplayHex));
    OnPropertyChanged(nameof(SelectedColorAlphaPercent));
    OnPropertyChanged(nameof(SelectedColorAlphaText));
  }

  /// <summary>
  /// Moves an overlay item in the display order. The order drives the preview,
  /// the live overlay and the saved settings.
  /// </summary>
  public void MoveOverlayItem(int from, int to)
  {
    if (from < 0 || from >= OverlayItems.Count || to < 0 || to >= OverlayItems.Count)
    {
      return;
    }

    if (OverlayItems[from].IsColorTarget || OverlayItems[to].IsColorTarget)
    {
      return;
    }

    if (from == to)
    {
      return;
    }

    OverlayItems.Move(from, to);
    SyncPreview();
    RaiseSettingsChanged(SettingsChangeArea.Appearance);
  }

  /// <summary>
  /// Reorders during a drag for immediate feedback without applying or saving;
  /// <see cref="CommitOverlayItemOrder"/> applies the result on drop.
  /// </summary>
  public void PreviewMoveOverlayItem(int from, int to)
  {
    if (from == to ||
        from < 0 || from >= OverlayItems.Count ||
        to < 0 || to >= OverlayItems.Count)
    {
      return;
    }

    OverlayItems.Move(from, to);
    SyncPreview();
  }

  /// <summary>Applies and saves the order reached by a finished drag.</summary>
  public void CommitOverlayItemOrder() =>
      RaiseSettingsChanged(SettingsChangeArea.Appearance);

  /// <summary>Puts the order back after a cancelled drag, without applying.</summary>
  public void RestoreOverlayItemOrder(IReadOnlyList<string> order)
  {
    ApplyOverlayItemOrder(order);
    SyncPreview();
  }

  public string AppVersionText
  {
    get
    {
      var version = typeof(SettingsViewModel).Assembly.GetName().Version;
      return "Version " + (version is null ? "1.2" : $"{version.Major}.{version.Minor}");
    }
  }

  public string DeveloperName => "Jsterz";

  public string DeveloperRole => "Developer";

  public string DeveloperLocation => "Remote";

  public string AboutDescription =>
      "System Monitor is a lightweight, always-on-top gaming overlay for Windows. " +
      "It surfaces FPS, CPU, GPU, memory, temperatures, clocks, VRAM and fan speeds " +
      "so you can keep an eye on performance without leaving your game.";

  /// <summary>True when PawnIO is installed, as reported by the About page state.</summary>
  public bool IsPawnIoInstalled => _pawnIoInstalled;

  /// <summary>Installed PawnIO version, or null when not installed or unknown.</summary>
  public Version? PawnIoVersion => _pawnIoVersion;

  /// <summary>Human-readable PawnIO installation status shown on the About page.</summary>
  public string PawnIoStatusText => _pawnIoInstalled
      ? (_pawnIoVersion is null ? "PawnIO is installed." : $"PawnIO {_pawnIoVersion} is installed.")
      : "PawnIO is not installed — CPU temperature and clock speed stay hidden without it.";

  /// <summary>Label for the PawnIO install/uninstall button.</summary>
  public string PawnIoActionLabel => _pawnIoInstalled ? "Uninstall PawnIO" : "Install PawnIO";

  /// <summary>True while a PawnIO install or uninstall is in progress.</summary>
  public bool IsPawnIoBusy => _pawnIoBusy;

  /// <summary>False while a PawnIO install or uninstall is in progress.</summary>
  public bool IsPawnIoActionEnabled => !_pawnIoBusy;

  /// <summary>Last PawnIO action result message, if any.</summary>
  public string? PawnIoMessage => _pawnIoMessage;

  /// <summary>True when there is a PawnIO action message to show.</summary>
  public bool HasPawnIoMessage => !string.IsNullOrWhiteSpace(_pawnIoMessage);

  /// <summary>
  /// Sets the installed PawnIO version (null when not installed) and notifies
  /// the dependent About-page properties.
  /// </summary>
  public void SetPawnIoVersion(Version? version)
  {
    _pawnIoInstalled = version is not null;
    _pawnIoVersion = version;
    OnPropertyChanged(nameof(IsPawnIoInstalled));
    OnPropertyChanged(nameof(PawnIoVersion));
    OnPropertyChanged(nameof(PawnIoStatusText));
    OnPropertyChanged(nameof(PawnIoActionLabel));
  }

  /// <summary>Sets whether a PawnIO install or uninstall is in progress.</summary>
  public void SetPawnIoBusy(bool busy)
  {
    _pawnIoBusy = busy;
    OnPropertyChanged(nameof(IsPawnIoBusy));
    OnPropertyChanged(nameof(IsPawnIoActionEnabled));
  }

  /// <summary>Sets the PawnIO action result message (null clears it).</summary>
  public void SetPawnIoMessage(string? message)
  {
    _pawnIoMessage = message;
    OnPropertyChanged(nameof(PawnIoMessage));
    OnPropertyChanged(nameof(HasPawnIoMessage));
  }

  public void ResetSelectedItemStyle()
  {
    if (SelectedOverlayItem is null)
    {
      return;
    }

    // ResetStyle suppresses its own Changed event, so refresh once here.
    SelectedOverlayItem.ResetStyle();
    SyncPreview();
    NotifyEditorChanged();
    RaiseSettingsChanged(SettingsChangeArea.Appearance);
  }

  private void OnOverlayItemChanged(object? sender, EventArgs e)
  {
    if (_loadingOverlayItems)
    {
      return;
    }

    SyncPreview();
    RaiseSettingsChanged(SettingsChangeArea.Appearance);
  }

  private void SyncPreview()
  {
    _preview.ApplyColors(_colors);
    var styles = new Dictionary<string, OverlayItemSettings>(StringComparer.Ordinal);

    foreach (var option in OverlayItems.Where(o => !o.IsColorTarget))
    {
      styles[option.Id] = option.ToSettings();
    }

    _preview.ApplyItems(styles, OverlayItems.Where(o => !o.IsColorTarget).Select(option => option.Id).ToList());
  }

  private void LoadOverlayItems(
      IReadOnlyDictionary<string, OverlayItemSettings>? items,
      IReadOnlyList<string>? order)
  {
    _loadingOverlayItems = true;

    try
    {
      var normalized = OverlayItemCatalog.Normalize(items);

      foreach (var option in OverlayItems.Where(o => !o.IsColorTarget))
      {
        if (normalized.TryGetValue(option.Id, out var settings))
        {
          option.Load(settings);
        }
      }

      ApplyOverlayItemOrder(order);

      var selected = OverlayItems.FirstOrDefault(o => o.Enabled) ?? OverlayItems.FirstOrDefault();
      SelectedOverlayItem = selected;
      EnsureSelectedElementRole();
    }
    finally
    {
      _loadingOverlayItems = false;
    }

    SyncPreview();
    NotifyEditorChanged();
  }

  /// <summary>
  /// Keeps a valid element role selected when the selected item did not
  /// change (so the <see cref="SelectedOverlayItem"/> setter early-returned).
  /// </summary>
  private void EnsureSelectedElementRole()
  {
    if (SelectedOverlayItem is { IsColorTarget: false } item)
    {
      if (_selectedElementRole is not { } role || item.GetElement(role) is null)
      {
        _selectedElementRole = item.ElementRoles.Count > 0 ? item.ElementRoles[0] : null;
      }
    }
    else
    {
      _selectedElementRole = null;
    }
  }

  /// <summary>Rearranges the collection in place to match the saved order.</summary>
  private void ApplyOverlayItemOrder(IReadOnlyList<string>? order)
  {
    var byId = OverlayItems.ToDictionary(option => option.Id, StringComparer.Ordinal);
    var position = 0;

    foreach (var id in OverlayItemCatalog.NormalizeOrder(order))
    {
      if (!byId.TryGetValue(id, out var option))
      {
        continue;
      }

      var current = OverlayItems.IndexOf(option);
      if (current != position)
      {
        OverlayItems.Move(current, position);
      }

      position++;
    }
  }

  private void ResetOverlayItems()
  {
    _loadingOverlayItems = true;

    try
    {
      foreach (var option in OverlayItems.Where(o => !o.IsColorTarget))
      {
        option.Load(OverlayItemCatalog.CreateDefault(option.Definition));
      }

      ApplyOverlayItemOrder(OverlayItemCatalog.Definitions.Select(d => d.Id).ToList());
      SelectedOverlayItem = OverlayItems.FirstOrDefault(o => o.Enabled) ?? OverlayItems.FirstOrDefault();
      EnsureSelectedElementRole();
    }
    finally
    {
      _loadingOverlayItems = false;
    }

    SyncPreview();
    NotifyEditorChanged();
  }

  public bool IsElevated { get; }

  public string ElevationText => IsElevated
      ? "Running as administrator — all sensors available."
      : "Not running as administrator — some CPU temperatures may be unavailable.";

  public ObservableCollection<MonitorOption> Monitors { get; } = new();

  /// <summary>Overlay display choices plus the automatic data-source entry.</summary>
  public ObservableCollection<MonitorOption> DataMonitors { get; } = new();

  public ObservableCollection<CornerOption> Corners { get; }

  public IReadOnlyList<OverlayColorOption> ColorOptions { get; }

  /// <summary>Default palette offered by the colour picker window.</summary>
  public IReadOnlyList<ColorSwatch> Swatches { get; }

  public OverlayColorOption? SelectedColorOption
  {
    get => _selectedColorOption;
    set
    {
      var previous = _selectedColorOption;
      if (!SetProperty(ref _selectedColorOption, value))
      {
        return;
      }

      if (previous is not null)
      {
        previous.IsSelected = false;
      }

      if (value is not null)
      {
        value.IsSelected = true;
      }

      OnPropertyChanged(nameof(SelectedColorBrush));
      OnPropertyChanged(nameof(SelectedColorDisplayHex));
      OnPropertyChanged(nameof(SelectedColorLabel));
      OnPropertyChanged(nameof(SelectedColorAlphaPercent));
      OnPropertyChanged(nameof(SelectedColorAlphaText));
    }
  }

  public Brush? SelectedColorBrush => SelectedColorOption?.Brush;

  public string SelectedColorDisplayHex => SelectedColorOption?.DisplayHex ?? string.Empty;

  /// <summary>
  /// Opacity of the selected colour, in percent (0 = fully transparent,
  /// 100 = solid). The RGB components are left untouched.
  /// </summary>
  public int SelectedColorAlphaPercent
  {
    get
    {
      if (SelectedColorOption?.Brush is SolidColorBrush brush)
      {
        return (int)Math.Round(brush.Color.A * 100.0 / 255.0, MidpointRounding.AwayFromZero);
      }

      return 100;
    }
    set
    {
      if (SelectedColorOption is null)
      {
        return;
      }

      var alpha = (byte)Math.Clamp(
          Math.Round(Math.Clamp(value, 0, 100) * 2.55, MidpointRounding.AwayFromZero), 0, 255);
      var color = SelectedColorOption.Brush is SolidColorBrush existing
          ? existing.Color
          : Colors.White;

      SelectedColorOption.SetHex($"#{alpha:X2}{color.R:X2}{color.G:X2}{color.B:X2}");
    }
  }

  public string SelectedColorAlphaText => $"{SelectedColorAlphaPercent:0}%";

  public string SelectedColorLabel => SelectedColorOption?.Label ?? "Select a colour";

  /// <summary>
  /// How often CPU, GPU, RAM and FPS readings refresh, in milliseconds
  /// (200–2000).
  /// </summary>
  public int UpdateIntervalMs
  {
    get => _updateIntervalMs;
    set
    {
      if (SetProperty(ref _updateIntervalMs, AppSettings.NormalizeUpdateInterval(value)))
      {
        OnPropertyChanged(nameof(UpdateIntervalSeconds));
        OnPropertyChanged(nameof(UpdateIntervalSecondsText));
        RaiseSettingsChanged(SettingsChangeArea.General);
      }
    }
  }

  /// <summary>
  /// The update interval in seconds, bound to the General card slider.
  /// Values snap to the nearest 0.1 s step and clamp to 0.2–2 s.
  /// </summary>
  public double UpdateIntervalSeconds
  {
    get => _updateIntervalMs / 1000.0;
    set
    {
      var normalized = AppSettings.NormalizeUpdateInterval(
          (int)Math.Round(value * 1000.0, MidpointRounding.AwayFromZero));

      if (normalized == _updateIntervalMs)
      {
        // Snap the slider back to the tick even when the stored value
        // did not change (e.g. floating-point dust from the drag).
        OnPropertyChanged(nameof(UpdateIntervalSeconds));
        return;
      }

      UpdateIntervalMs = normalized;
    }
  }

  /// <summary>Formatted update interval shown beside the slider, e.g. "1.5 s".</summary>
  public string UpdateIntervalSecondsText => $"{_updateIntervalMs / 1000.0:0.#} s";

  public Brush PreviewBackgroundBrush => GetBrush(OverlayColorTarget.Background);

  public Brush PreviewBorderBrush => GetBrush(OverlayColorTarget.Border);

  /// <summary>Matches the live overlay's configured border thickness.</summary>
  public Thickness PreviewBorderThickness => new(BorderThickness);

  public Brush PreviewHeadingBrush => GetBrush(OverlayColorTarget.Heading);

  public Brush PreviewTextBrush => GetBrush(OverlayColorTarget.Text);

  public Brush PreviewAccentBrush => GetBrush(OverlayColorTarget.Accent);

  public Brush PreviewCpuBarBrush => GetBrush(OverlayColorTarget.CpuBar);

  public Brush PreviewGpuBarBrush => GetBrush(OverlayColorTarget.GpuBar);

  public Brush PreviewRamBarBrush => GetBrush(OverlayColorTarget.RamBar);

  public Brush PreviewGraphBrush => GetBrush(OverlayColorTarget.Graph);

  public Brush PreviewPanelBrush => GetBrush(OverlayColorTarget.BarsAndGraph);

  public Brush PreviewBarTrackBrush => GetBrush(OverlayColorTarget.BarsAndGraph);

  /// <summary>Raised when a settable property changes outside a suspension scope.</summary>
  public event Action<SettingsChangeArea>? SettingsChanged;

  private void RaiseSettingsChanged(SettingsChangeArea area)
  {
    if (IsApplyingSuspended)
    {
      return;
    }

    SettingsChanged?.Invoke(area);
  }

  public MonitorOption? SelectedMonitor
  {
    get => _selectedMonitor;
    set
    {
      if (SetProperty(ref _selectedMonitor, value))
      {
        // Track the effective device name so a later refresh (or the
        // async cold-start fill) can recover it when the selection is
        // temporarily null; a null selection keeps the last request.
        if (value is not null)
        {
          _requestedMonitorDeviceName = value.DeviceName;
        }

        RaiseSettingsChanged(SettingsChangeArea.Display);
      }
    }
  }

  public MonitorOption? SelectedDataMonitor
  {
    get => _selectedDataMonitor;
    set
    {
      if (SetProperty(ref _selectedDataMonitor, value))
      {
        if (value is not null)
        {
          _requestedDataMonitorDeviceName = value.DeviceName;
        }

        RaiseSettingsChanged(SettingsChangeArea.Display);
      }
    }
  }

  public CornerOption SelectedCorner
  {
    get => _selectedCorner;
    set
    {
      if (SetProperty(ref _selectedCorner, value))
      {
        OnPropertyChanged(nameof(IsCustomCorner));
        RaiseSettingsChanged(SettingsChangeArea.Display);
      }
    }
  }

  public bool IsCustomCorner => SelectedCorner.Value == OverlayCorner.Custom;

  /// <summary>
  /// Updates the custom overlay position and its dropdown label, and selects
  /// the Custom entry. Called while the user drags the overlay.
  /// </summary>
  public void UpdateCustomPosition(int x, int y)
  {
    // Passive sync only: called per mouse-move while dragging (and by the
    // app while applying), so it must never trigger an apply/save itself.
    // The drag-end handler in the app persists the final position.
    using var _ = SuspendApplying();

    _customX = Math.Max(0, x);
    _customY = Math.Max(0, y);
    _customPositionSet = true;
    SetCustomLabel($"Custom ({_customX}, {_customY})");

    // The Custom entry is a persistent instance, so a drag never churns
    // the collection; this only adopts it when the app pushes a position
    // while another corner is selected.
    if (!ReferenceEquals(SelectedCorner, _customCorner))
    {
      SelectedCorner = _customCorner;
    }
  }

  private void ResetCustomPosition()
  {
    _customX = -1;
    _customY = -1;
    _customPositionSet = false;
    SetCustomLabel("Custom");
  }

  /// <summary>
  /// Updates the persistent Custom entry's label in place.
  /// <see cref="CornerOption.Label"/> raises change notifications, so the
  /// closed dropdown's selection box repaints without replacing the
  /// collection entry (a replacement would churn the collection on every
  /// drag mouse-move and orphan any selection referencing the old
  /// instance).
  /// </summary>
  private void SetCustomLabel(string label) => _customCorner.Label = label;

  public double OpacityPercent
  {
    get => _opacityPercent;
    set
    {
      if (SetProperty(ref _opacityPercent, Math.Clamp(value, 0, 100)))
      {
        OnPropertyChanged(nameof(OpacityText));
        RaiseSettingsChanged(SettingsChangeArea.Appearance);
      }
    }
  }

  public string OpacityText => $"{OpacityPercent:0}%";

  /// <summary>
  /// User scaling multiplier for the overlay, in percent of the automatic
  /// resolution-scaled size.
  /// </summary>
  public int ScalePercent
  {
    get => _scalePercent;
    set
    {
      if (SetProperty(ref _scalePercent, Math.Clamp(value, 25, 300)))
      {
        OnPropertyChanged(nameof(ScaleText));
        RaiseSettingsChanged(SettingsChangeArea.Appearance);
      }
    }
  }

  public int BorderThickness
  {
    get => _borderThickness;
    set
    {
      if (SetProperty(ref _borderThickness, Math.Clamp(value, 1, 8)))
      {
        OnPropertyChanged(nameof(BorderThicknessText));
        OnPropertyChanged(nameof(PreviewBorderThickness));
        RaiseSettingsChanged(SettingsChangeArea.Appearance);
      }
    }
  }

  public string BorderThicknessText => $"{BorderThickness} px";

  public string ScaleText => $"{ScalePercent:0}%";

  public bool ShowOverlayOnStart
  {
    get => _showOverlayOnStart;
    set
    {
      if (SetProperty(ref _showOverlayOnStart, value))
      {
        RaiseSettingsChanged(SettingsChangeArea.Startup);
      }
    }
  }

  public bool HideOverlayOnHover
  {
    get => _hideOverlayOnHover;
    set
    {
      if (SetProperty(ref _hideOverlayOnHover, value))
      {
        RaiseSettingsChanged(SettingsChangeArea.Appearance);
      }
    }
  }

  private const int MaxFadeDurationMs = 60000;

  /// <summary>
  /// Time in milliseconds a hovered overlay takes to fade away to fully
  /// transparent. 0 means it hides immediately.
  /// </summary>
  public int HideOverlayFadeAwayMs
  {
    get => _hideOverlayFadeAwayMs;
    set
    {
      if (SetProperty(ref _hideOverlayFadeAwayMs, Math.Clamp(value, 0, MaxFadeDurationMs)))
      {
        RaiseSettingsChanged(SettingsChangeArea.Appearance);
      }
    }
  }

  /// <summary>
  /// Time in milliseconds a hover-hidden overlay takes to fade back to
  /// full opacity after the mouse leaves it. 0 means it reappears
  /// immediately.
  /// </summary>
  public int HideOverlayReappearDelayMs
  {
    get => _hideOverlayReappearDelayMs;
    set
    {
      if (SetProperty(ref _hideOverlayReappearDelayMs, Math.Clamp(value, 0, MaxFadeDurationMs)))
      {
        RaiseSettingsChanged(SettingsChangeArea.Appearance);
      }
    }
  }

  public bool StartWithWindows
  {
    get => _startWithWindows;
    set
    {
      if (SetProperty(ref _startWithWindows, value))
      {
        RaiseSettingsChanged(SettingsChangeArea.Startup);
      }
    }
  }

  public bool StartMinimized
  {
    get => _startMinimized;
    set
    {
      if (SetProperty(ref _startMinimized, value))
      {
        RaiseSettingsChanged(SettingsChangeArea.Startup);
      }
    }
  }

  public bool MinimizeOnClose
  {
    get => _minimizeOnClose;
    set
    {
      if (SetProperty(ref _minimizeOnClose, value))
      {
        RaiseSettingsChanged(SettingsChangeArea.Startup);
      }
    }
  }

  public uint HotkeyModifiers => _hotkeyModifiers;

  public uint HotkeyVirtualKey => _hotkeyVirtualKey;

  public string HotkeyText => HotkeyFormatter.Format(HotkeyModifiers, HotkeyVirtualKey);

  public uint MonitorHotkeyModifiers => _monitorHotkeyModifiers;

  public uint MonitorHotkeyVirtualKey => _monitorHotkeyVirtualKey;

  public string MonitorHotkeyText => HotkeyFormatter.Format(MonitorHotkeyModifiers, MonitorHotkeyVirtualKey);

  public uint PositionHotkeyModifiers => _positionHotkeyModifiers;

  public uint PositionHotkeyVirtualKey => _positionHotkeyVirtualKey;

  public string PositionHotkeyText => HotkeyFormatter.Format(PositionHotkeyModifiers, PositionHotkeyVirtualKey);

  public string? ErrorMessage
  {
    get => _saveErrorMessage ?? _noticeMessage;
    set
    {
      if (!string.Equals(_noticeMessage, value, StringComparison.Ordinal))
      {
        _noticeMessage = value;
        OnPropertyChanged(nameof(ErrorMessage));
        OnPropertyChanged(nameof(HasError));
      }
    }
  }

  public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

  public SettingsSaveState SaveState
  {
    get => _saveState;
    private set
    {
      if (SetProperty(ref _saveState, value))
      {
        OnPropertyChanged(nameof(SaveStatusText));
        OnPropertyChanged(nameof(HasSaveError));
      }
    }
  }

  public string SaveStatusText => SaveState switch
  {
    SettingsSaveState.Saving => "Saving changes…",
    SettingsSaveState.NotSaved => "✕ Changes are not saved",
    _ => "✓ Changes are saved automatically."
  };

  public bool HasSaveError => SaveState == SettingsSaveState.NotSaved;

  public void SetSavePending()
  {
    SaveState = SettingsSaveState.Saving;
    _saveErrorMessage = null;
    NotifySaveStateChanged();
  }

  public void SetSaveSucceeded()
  {
    SaveState = SettingsSaveState.Saved;
    _saveErrorMessage = null;
    NotifySaveStateChanged();
  }

  public void SetSaveFailed(string? message)
  {
    SaveState = SettingsSaveState.NotSaved;
    _saveErrorMessage = !string.IsNullOrWhiteSpace(message)
        ? message
        : "Settings could not be saved and will only apply for this session.";
    NotifySaveStateChanged();
  }

  private void NotifySaveStateChanged()
  {
    OnPropertyChanged(nameof(SaveStatusText));
    OnPropertyChanged(nameof(HasSaveError));
    OnPropertyChanged(nameof(ErrorMessage));
    OnPropertyChanged(nameof(HasError));
  }

  public string HardwareStatus
  {
    get => _hardwareStatus;
    private set => SetProperty(ref _hardwareStatus, value);
  }

  public string FpsStatus
  {
    get => _fpsStatus;
    private set => SetProperty(ref _fpsStatus, value);
  }

  public string CpuLiveText
  {
    get => _cpuLiveText;
    private set => SetProperty(ref _cpuLiveText, value);
  }

  public string GpuLiveText
  {
    get => _gpuLiveText;
    private set => SetProperty(ref _gpuLiveText, value);
  }

  public string RamLiveText
  {
    get => _ramLiveText;
    private set => SetProperty(ref _ramLiveText, value);
  }

  public string FpsLiveText
  {
    get => _fpsLiveText;
    private set => SetProperty(ref _fpsLiveText, value);
  }

  /// <summary>Name of the process the FPS is measured from, shown as the target.</summary>
  public string TargetLiveText
  {
    get => _targetLiveText;
    private set => SetProperty(ref _targetLiveText, value);
  }

  public string CpuClockLiveText
  {
    get => _cpuClockLiveText;
    private set => SetProperty(ref _cpuClockLiveText, value);
  }

  public string FrameTimeLiveText
  {
    get => _frameTimeLiveText;
    private set => SetProperty(ref _frameTimeLiveText, value);
  }

  public string PointOnePercentLowLiveText
  {
    get => _pointOnePercentLowLiveText;
    private set => SetProperty(ref _pointOnePercentLowLiveText, value);
  }

  public string GpuClockLiveText
  {
    get => _gpuClockLiveText;
    private set => SetProperty(ref _gpuClockLiveText, value);
  }

  public string GpuVramLiveText
  {
    get => _gpuVramLiveText;
    private set => SetProperty(ref _gpuVramLiveText, value);
  }

  public string GpuVramTempLiveText
  {
    get => _gpuVramTempLiveText;
    private set => SetProperty(ref _gpuVramTempLiveText, value);
  }

  public string GpuFanLiveText
  {
    get => _gpuFanLiveText;
    private set => SetProperty(ref _gpuFanLiveText, value);
  }

  public string RamSpeedLiveText
  {
    get => _ramSpeedLiveText;
    private set => SetProperty(ref _ramSpeedLiveText, value);
  }

  public string FanLiveText
  {
    get => _fanLiveText;
    private set => SetProperty(ref _fanLiveText, value);
  }

  public bool HasSecondGpu
  {
    get => _hasSecondGpu;
    private set => SetProperty(ref _hasSecondGpu, value);
  }

  /// <summary>Explains why CPU temperature/clock rows are hidden, when applicable.</summary>
  public string CpuSensorNotice
  {
    get => _cpuSensorNotice;
    private set => SetProperty(ref _cpuSensorNotice, value);
  }

  public bool HasCpuSensorNotice
  {
    get => _hasCpuSensorNotice;
    private set => SetProperty(ref _hasCpuSensorNotice, value);
  }

  public bool HasFpsRow
  {
    get => _hasFpsRow;
    private set => SetProperty(ref _hasFpsRow, value);
  }

  public bool HasRamRow
  {
    get => _hasRamRow;
    private set => SetProperty(ref _hasRamRow, value);
  }

  public bool HasTargetRow
  {
    get => _hasTargetRow;
    private set => SetProperty(ref _hasTargetRow, value);
  }

  public bool HasCpuClockRow
  {
    get => _hasCpuClockRow;
    private set => SetProperty(ref _hasCpuClockRow, value);
  }

  public bool HasFrameTimeRow
  {
    get => _hasFrameTimeRow;
    private set => SetProperty(ref _hasFrameTimeRow, value);
  }

  public bool HasPointOnePercentLowRow
  {
    get => _hasPointOnePercentLowRow;
    private set => SetProperty(ref _hasPointOnePercentLowRow, value);
  }

  public bool HasFanRow
  {
    get => _hasFanRow;
    private set => SetProperty(ref _hasFanRow, value);
  }

  public bool HasFirstGpu
  {
    get => _hasFirstGpu;
    private set => SetProperty(ref _hasFirstGpu, value);
  }

  /// <summary>True when the primary GPU's merged usage/temperature/clock row has any reading.</summary>
  public bool HasFirstGpuSummary
  {
    get => _hasFirstGpuSummary;
    private set => SetProperty(ref _hasFirstGpuSummary, value);
  }

  /// <summary>True when the primary GPU's merged VRAM/power row has any reading.</summary>
  public bool HasFirstGpuMemory
  {
    get => _hasFirstGpuMemory;
    private set => SetProperty(ref _hasFirstGpuMemory, value);
  }

  public bool HasFirstGpuUsage
  {
    get => _hasFirstGpuUsage;
    private set => SetProperty(ref _hasFirstGpuUsage, value);
  }

  public bool HasFirstGpuTemp
  {
    get => _hasFirstGpuTemp;
    private set => SetProperty(ref _hasFirstGpuTemp, value);
  }

  public bool HasFirstGpuClock
  {
    get => _hasFirstGpuClock;
    private set => SetProperty(ref _hasFirstGpuClock, value);
  }

  public bool HasFirstGpuVram
  {
    get => _hasFirstGpuVram;
    private set => SetProperty(ref _hasFirstGpuVram, value);
  }

  public bool HasFirstGpuPower
  {
    get => _hasFirstGpuPower;
    private set => SetProperty(ref _hasFirstGpuPower, value);
  }

  public bool HasFirstGpuFan
  {
    get => _hasFirstGpuFan;
    private set => SetProperty(ref _hasFirstGpuFan, value);
  }

  /// <summary>True when the second GPU's merged usage/temperature/clock row has any reading.</summary>
  public bool HasSecondGpuSummary
  {
    get => _hasSecondGpuSummary;
    private set => SetProperty(ref _hasSecondGpuSummary, value);
  }

  /// <summary>True when the second GPU's VRAM row has any reading.</summary>
  public bool HasSecondGpuMemory
  {
    get => _hasSecondGpuMemory;
    private set => SetProperty(ref _hasSecondGpuMemory, value);
  }

  public bool HasSecondGpuUsage
  {
    get => _hasSecondGpuUsage;
    private set => SetProperty(ref _hasSecondGpuUsage, value);
  }

  public bool HasSecondGpuTemp
  {
    get => _hasSecondGpuTemp;
    private set => SetProperty(ref _hasSecondGpuTemp, value);
  }

  public bool HasSecondGpuClock
  {
    get => _hasSecondGpuClock;
    private set => SetProperty(ref _hasSecondGpuClock, value);
  }

  public bool HasSecondGpuVram
  {
    get => _hasSecondGpuVram;
    private set => SetProperty(ref _hasSecondGpuVram, value);
  }

  public bool HasSecondGpuFan
  {
    get => _hasSecondGpuFan;
    private set => SetProperty(ref _hasSecondGpuFan, value);
  }

  /// <summary>Label for the primary GPU: "GPU 1" when a second GPU exists, else "GPU".</summary>
  public string FirstGpuLabel
  {
    get => _firstGpuLabel;
    private set => SetProperty(ref _firstGpuLabel, value);
  }

  public string FirstGpuUsageLiveText
  {
    get => _firstGpuUsageLiveText;
    private set => SetProperty(ref _firstGpuUsageLiveText, value);
  }

  public string FirstGpuTempLiveText
  {
    get => _firstGpuTempLiveText;
    private set => SetProperty(ref _firstGpuTempLiveText, value);
  }

  public string FirstGpuClockLiveText
  {
    get => _firstGpuClockLiveText;
    private set => SetProperty(ref _firstGpuClockLiveText, value);
  }

  public string FirstGpuVramLiveText
  {
    get => _firstGpuVramLiveText;
    private set => SetProperty(ref _firstGpuVramLiveText, value);
  }

  public string FirstGpuPowerLiveText
  {
    get => _firstGpuPowerLiveText;
    private set => SetProperty(ref _firstGpuPowerLiveText, value);
  }

  public string FirstGpuFanLiveText
  {
    get => _firstGpuFanLiveText;
    private set => SetProperty(ref _firstGpuFanLiveText, value);
  }

  public string SecondGpuUsageLiveText
  {
    get => _secondGpuUsageLiveText;
    private set => SetProperty(ref _secondGpuUsageLiveText, value);
  }

  public string SecondGpuTempLiveText
  {
    get => _secondGpuTempLiveText;
    private set => SetProperty(ref _secondGpuTempLiveText, value);
  }

  public string SecondGpuClockLiveText
  {
    get => _secondGpuClockLiveText;
    private set => SetProperty(ref _secondGpuClockLiveText, value);
  }

  public string SecondGpuVramLiveText
  {
    get => _secondGpuVramLiveText;
    private set => SetProperty(ref _secondGpuVramLiveText, value);
  }

  public string SecondGpuFanLiveText
  {
    get => _secondGpuFanLiveText;
    private set => SetProperty(ref _secondGpuFanLiveText, value);
  }

  /// <summary>Operating system name and build shown in the PC specs card.</summary>
  public string OsSpecLiveText
  {
    get => _osSpecLiveText;
    private set => SetProperty(ref _osSpecLiveText, value);
  }

  /// <summary>System manufacturer/model shown in the PC specs card.</summary>
  public string SystemModelLiveText
  {
    get => _systemModelLiveText;
    private set => SetProperty(ref _systemModelLiveText, value);
  }

  /// <summary>Motherboard manufacturer/product shown in the PC specs card.</summary>
  public string BaseBoardLiveText
  {
    get => _baseBoardLiveText;
    private set => SetProperty(ref _baseBoardLiveText, value);
  }

  /// <summary>BIOS version shown in the PC specs card.</summary>
  public string BiosSpecLiveText
  {
    get => _biosSpecLiveText;
    private set => SetProperty(ref _biosSpecLiveText, value);
  }

  /// <summary>CPU model name shown in the PC specs card.</summary>
  public string CpuModelLiveText
  {
    get => _cpuModelLiveText;
    private set => SetProperty(ref _cpuModelLiveText, value);
  }

  /// <summary>Primary GPU model name shown in the PC specs card.</summary>
  public string GpuModelLiveText
  {
    get => _gpuModelLiveText;
    private set => SetProperty(ref _gpuModelLiveText, value);
  }

  /// <summary>Second GPU model name shown in the PC specs card when present.</summary>
  public string SecondGpuNameLiveText
  {
    get => _secondGpuNameLiveText;
    private set => SetProperty(ref _secondGpuNameLiveText, value);
  }

  /// <summary>Installed RAM capacity and speed shown in the PC specs card.</summary>
  public string RamSpecLiveText
  {
    get => _ramSpecLiveText;
    private set => SetProperty(ref _ramSpecLiveText, value);
  }

  public void SelectColor(OverlayColorTarget target)
  {
    SelectedColorOption = ColorOptions.FirstOrDefault(o => o.Target == target);

    var targetOption = OverlayItems.FirstOrDefault(o =>
        o.IsColorTarget && o.ColorTarget == target);
    if (targetOption is not null)
    {
      if (!ReferenceEquals(SelectedOverlayItem, targetOption))
      {
        SelectedOverlayItem = targetOption;
      }
      else
      {
        _selectedElementRole = null;
        NotifyEditorChanged();
      }
    }
  }

  /// <summary>Applies a picker result to the currently selected global colour.</summary>
  public void SetSelectedColor(string hex)
  {
    if (SelectedColorOption is null ||
        !OverlayColors.TryNormalizeHex(hex, out var normalized))
    {
      return;
    }

    SetOptionHex(SelectedColorOption, PreserveAlpha(SelectedColorOption, normalized));
  }

  /// <summary>
  /// Applies a picker result to one exact colour slot of the selected element,
  /// so opening the picker from the front or back square edits only that slot.
  /// </summary>
  public void SetSelectedElementColor(string hex, bool background)
  {
    if (SelectedElementItem is not { } item || ActiveElementRole is not { } role ||
        (background && !SelectedElementHasBackgroundColor) ||
        !OverlayColors.TryNormalizeHex(hex, out var normalized))
    {
      return;
    }

    if (background)
    {
      item.UpdateElement(role, element => element.BackgroundColor = normalized);
    }
    else
    {
      item.UpdateElement(role, element => element.Color = normalized);
    }

    NotifyEditorChanged();
  }

  /// <summary>
  /// Current explicit override for an element colour slot (empty when the
  /// slot inherits its palette colour), used to undo a cancelled picker.
  /// </summary>
  public string? SelectedElementColorOverride(bool background)
  {
    if (SelectedElementItem is not { } item || ActiveElementRole is not { } role ||
        (background && !SelectedElementHasBackgroundColor))
    {
      return null;
    }

    var element = item.GetElement(role);
    if (element is null)
    {
      return null;
    }

    return background ? element.BackgroundColor : element.Color;
  }

  /// <summary>Restores a previously captured element colour-slot override.</summary>
  public void RestoreSelectedElementColor(string? hex, bool background)
  {
    if (SelectedElementItem is not { } item || ActiveElementRole is not { } role ||
        (background && !SelectedElementHasBackgroundColor))
    {
      return;
    }

    var value = !string.IsNullOrWhiteSpace(hex) &&
        OverlayColors.TryNormalizeHex(hex, out var normalized)
            ? normalized
            : string.Empty;

    if (background)
    {
      item.UpdateElement(role, element => element.BackgroundColor = value);
    }
    else
    {
      item.UpdateElement(role, element => element.Color = value);
    }

    NotifyEditorChanged();
  }

  /// <summary>Restores only the currently selected colour to its default.</summary>
  public void ResetSelectedColor()
  {
    SelectedColorOption?.SetHex(SelectedColorOption.DefaultHex);
  }

  public void ResetColors()
  {
    var defaults = new OverlayColors();

    _suppressColorUpdates = true;
    try
    {
      foreach (var option in ColorOptions)
      {
        option.SetHex(defaults.Get(option.Target));
      }
    }
    finally
    {
      _suppressColorUpdates = false;
    }

    _colors = defaults;
    RaisePreviewBrushes();
    _preview.ApplyColors(_colors);
    RaiseSettingsChanged(SettingsChangeArea.Appearance);
  }

  /// <summary>
  /// Restores every settable option to its default: overlay display, data
  /// source, corner, scale, opacity, update interval, start-up behaviour,
  /// hotkey and colours.
  /// </summary>
  public void ResetToDefaults()
  {
    var defaults = new AppSettings();

    // All resets happen under suspension and end in ONE aggregate apply,
    // so a mid-sequence failure can never leave a partially-reset state
    // visible; the single apply re-registers all three hotkeys together.
    using (SuspendApplying())
    {
      SelectedMonitor = Monitors.FirstOrDefault(m => m.IsPrimary) ?? Monitors.FirstOrDefault();
      SelectedDataMonitor = DataMonitors.FirstOrDefault();
      SelectedCorner = Corners.FirstOrDefault(c => c.Value == defaults.OverlayCorner) ?? Corners[0];
      ResetCustomPosition();
      OpacityPercent = Math.Clamp(defaults.OverlayOpacity * 100.0, 0, 100);
      ScalePercent = defaults.OverlayScalePercent;
      ShowOverlayOnStart = defaults.ShowOverlayOnStart;
      HideOverlayOnHover = defaults.HideOverlayOnHover;
      HideOverlayFadeAwayMs = defaults.HideOverlayFadeAwayMs;
      HideOverlayReappearDelayMs = defaults.HideOverlayReappearDelayMs;
      UpdateIntervalMs = defaults.UpdateIntervalMs;
      StartWithWindows = defaults.StartWithWindows;
      StartMinimized = defaults.StartMinimized;
      MinimizeOnClose = defaults.MinimizeOnClose;
      SetHotkey(defaults.HotkeyModifiers, defaults.HotkeyVirtualKey);
      SetMonitorHotkey(defaults.MonitorHotkeyModifiers, defaults.MonitorHotkeyVirtualKey);
      SetPositionHotkey(defaults.PositionHotkeyModifiers, defaults.PositionHotkeyVirtualKey);
      ResetColors();
      ResetOverlayItems();
    }

    RaiseSettingsChanged(SettingsChangeArea.All);
  }

  private void SetOptionHex(OverlayColorOption option, string hex) => option.SetHex(hex);

  private void OnColorOptionChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (_suppressColorUpdates ||
        e.PropertyName != nameof(OverlayColorOption.Hex) ||
        sender is not OverlayColorOption option)
    {
      return;
    }

    _colors.Set(option.Target, option.Hex);

    // Only the preview properties backed by this colour repaint; a full
    // RaisePreviewBrushes runs on load/reset instead of on every edit.
    RaisePreviewBrush(option.Target);
    _preview.ApplyColors(_colors);

    if (ReferenceEquals(option, SelectedColorOption))
    {
      OnPropertyChanged(nameof(SelectedColorBrush));
      OnPropertyChanged(nameof(SelectedColorDisplayHex));
      OnPropertyChanged(nameof(SelectedColorAlphaPercent));
      OnPropertyChanged(nameof(SelectedColorAlphaText));
    }

    RaiseSettingsChanged(SettingsChangeArea.Appearance);
  }

  /// <summary>Raises the preview brush properties backed by the given colour.</summary>
  private void RaisePreviewBrush(OverlayColorTarget target)
  {
    switch (target)
    {
      case OverlayColorTarget.Background:
        OnPropertyChanged(nameof(PreviewBackgroundBrush));
        break;
      case OverlayColorTarget.Border:
        OnPropertyChanged(nameof(PreviewBorderBrush));
        break;
      case OverlayColorTarget.Heading:
        OnPropertyChanged(nameof(PreviewHeadingBrush));
        break;
      case OverlayColorTarget.Text:
        OnPropertyChanged(nameof(PreviewTextBrush));
        break;
      case OverlayColorTarget.Accent:
        OnPropertyChanged(nameof(PreviewAccentBrush));
        break;
      case OverlayColorTarget.CpuBar:
        OnPropertyChanged(nameof(PreviewCpuBarBrush));
        break;
      case OverlayColorTarget.GpuBar:
        OnPropertyChanged(nameof(PreviewGpuBarBrush));
        break;
      case OverlayColorTarget.RamBar:
        OnPropertyChanged(nameof(PreviewRamBarBrush));
        break;
      case OverlayColorTarget.Graph:
        OnPropertyChanged(nameof(PreviewGraphBrush));
        break;
      case OverlayColorTarget.BarsAndGraph:
        OnPropertyChanged(nameof(PreviewPanelBrush));
        OnPropertyChanged(nameof(PreviewBarTrackBrush));
        break;
      case OverlayColorTarget.Warm:
      case OverlayColorTarget.Hot:
        // Temperature alert colours are not part of the preview.
        break;
    }
  }

  private void RaisePreviewBrushes()
  {
    OnPropertyChanged(nameof(PreviewBackgroundBrush));
    OnPropertyChanged(nameof(PreviewBorderBrush));
    OnPropertyChanged(nameof(PreviewHeadingBrush));
    OnPropertyChanged(nameof(PreviewTextBrush));
    OnPropertyChanged(nameof(PreviewAccentBrush));
    OnPropertyChanged(nameof(PreviewCpuBarBrush));
    OnPropertyChanged(nameof(PreviewGpuBarBrush));
    OnPropertyChanged(nameof(PreviewRamBarBrush));
    OnPropertyChanged(nameof(PreviewGraphBrush));
    OnPropertyChanged(nameof(PreviewPanelBrush));
    OnPropertyChanged(nameof(PreviewBarTrackBrush));
    OnPropertyChanged(nameof(SelectedColorBrush));
    OnPropertyChanged(nameof(SelectedColorDisplayHex));
    OnPropertyChanged(nameof(SelectedColorAlphaPercent));
    OnPropertyChanged(nameof(SelectedColorAlphaText));
  }

  private Brush GetBrush(OverlayColorTarget target)
  {
    var option = ColorOptions.FirstOrDefault(o => o.Target == target);
    return option?.Brush ?? OverlayColors.CreateBrush(OverlayColors.DefaultText);
  }

  private static string PreserveAlpha(OverlayColorOption option, string normalized)
  {
    // A six-digit value leaves existing partial transparency alone so editing
    // the background or border does not make the overlay suddenly opaque.
    // Picking an opaque colour after Transparent (alpha 0) does restore
    // visibility instead of silently leaving the colour invisible.
    if (normalized.Length == 7 &&
        option.Brush is SolidColorBrush brush &&
        brush.Color.A is > 0 and < byte.MaxValue)
    {
      return $"#{brush.Color.A:X2}{normalized[1..]}";
    }

    return normalized;
  }

  public void RefreshMonitors()
  {
    var dispatcher = Application.Current?.Dispatcher;

    if (dispatcher is null)
    {
      // No UI thread to hop (unit tests): enumerate inline.
      ApplyMonitors(MonitorEnumerator.GetScreens(forceRefresh: true)
          .Select(screen => screen.ToOption())
          .ToList());
      return;
    }

    if (_refreshingMonitors)
    {
      // A refresh is already in flight; its result lands shortly.
      return;
    }

    _refreshingMonitors = true;

    // Enumerating displays costs several P/Invokes per screen (friendly
    // name + DPI), which used to freeze the UI thread on every settings
    // show and refresh click; run it in the background and apply the
    // fresh list on the dispatcher.
    _ = Task.Run(() =>
    {
      List<MonitorOption>? options = null;

      try
      {
        options = MonitorEnumerator.GetScreens(forceRefresh: true)
            .Select(screen => screen.ToOption())
            .ToList();
      }
      catch (Exception)
      {
        // Enumeration failed; keep the current lists.
      }

      dispatcher.BeginInvoke(() =>
      {
        try
        {
          if (options is not null)
          {
            ApplyMonitors(options);
          }
        }
        finally
        {
          _refreshingMonitors = false;
        }
      });
    });
  }

  private void ApplyMonitors(IReadOnlyList<MonitorOption> options)
  {
    var previousMonitor = SelectedMonitor;
    var previousDataMonitor = SelectedDataMonitor;

    // Clearing and repopulating the lists makes the bound ComboBoxes push
    // null selections; suspend applying so a refresh never persists an
    // empty monitor or moves the overlay. The selection reconciles by
    // device name against the current selection, or — when the selection
    // is still null (the async cold-start fill racing a settings load) —
    // against the REQUESTED device name from the settings, so a saved
    // secondary monitor is not silently replaced by the primary. Only a
    // requested name that no longer exists falls back to the primary /
    // automatic entry, matching Resolve()'s behaviour for a genuinely
    // disconnected display.
    var requestedMonitor = SelectedMonitor?.DeviceName ?? _requestedMonitorDeviceName;
    var requestedDataMonitor = SelectedDataMonitor?.DeviceName ?? _requestedDataMonitorDeviceName;

    using (SuspendApplying())
    {
      Monitors.Clear();
      DataMonitors.Clear();
      DataMonitors.Add(MonitorOption.Automatic);

      foreach (var option in options)
      {
        Monitors.Add(option);
        DataMonitors.Add(option);
      }

      SelectedMonitor = Monitors.FirstOrDefault(m =>
                           string.Equals(m.DeviceName, requestedMonitor, StringComparison.OrdinalIgnoreCase))
                       ?? Monitors.FirstOrDefault(m => m.IsPrimary)
                       ?? Monitors.FirstOrDefault();

      SelectedDataMonitor = DataMonitors.FirstOrDefault(m =>
                                string.Equals(m.DeviceName, requestedDataMonitor, StringComparison.OrdinalIgnoreCase))
                            ?? DataMonitors.FirstOrDefault();
    }

    // A corrected selection (the display it named is gone) applies so
    // the overlay and the app agree on the fallback screen.
    if ((previousMonitor is not null && previousMonitor != SelectedMonitor) ||
        (previousDataMonitor is not null && previousDataMonitor != SelectedDataMonitor))
    {
      RaiseSettingsChanged(SettingsChangeArea.Display);
    }
  }

  public void LoadFrom(AppSettings settings)
  {
    RestoreFrom(settings);

    // One aggregate apply reconciles any drift between the app state and
    // this snapshot (the settings window suppresses it while loading, so
    // showing the window does not re-apply unchanged settings).
    RaiseSettingsChanged(SettingsChangeArea.All);
  }

  /// <summary>
  /// Copies an authoritative snapshot into the view model WITHOUT raising
  /// <see cref="SettingsChanged"/>: a pure state restore used after a
  /// failed apply (e.g. a rejected hotkey during reset-to-defaults), so
  /// the UI shows exactly what is live and no nested apply can adopt or
  /// persist values that never went live.
  /// </summary>
  public void RestoreFrom(AppSettings settings)
  {
    using (SuspendApplying())
    {
      // Remember the saved device names before touching the selections:
      // with the monitor list still empty (cold start) the selections
      // become null and the async fill reconciles against these.
      SelectedMonitor = Monitors.FirstOrDefault(m =>
                           string.Equals(m.DeviceName, settings.MonitorDeviceName, StringComparison.OrdinalIgnoreCase))
                       ?? Monitors.FirstOrDefault(m => m.IsPrimary)
                       ?? Monitors.FirstOrDefault();

      SelectedDataMonitor = DataMonitors.FirstOrDefault(m =>
                               string.Equals(m.DeviceName, settings.DataMonitorDeviceName, StringComparison.OrdinalIgnoreCase))
                           ?? DataMonitors.FirstOrDefault();

      _requestedMonitorDeviceName = settings.MonitorDeviceName;
      _requestedDataMonitorDeviceName = settings.DataMonitorDeviceName;

      SelectedCorner = Corners.FirstOrDefault(c => c.Value == settings.OverlayCorner) ?? Corners[0];
      _customX = settings.OverlayCustomX;
      _customY = settings.OverlayCustomY;
      _customPositionSet = settings.OverlayCustomPositionSet;
      if (!_customPositionSet)
      {
        ResetCustomPosition();
      }
      else
      {
        SetCustomLabel($"Custom ({_customX}, {_customY})");
        if (SelectedCorner.Value == OverlayCorner.Custom)
        {
          SelectedCorner = _customCorner;
        }
      }
      OpacityPercent = Math.Clamp(settings.OverlayOpacity * 100.0, 0, 100);
      ScalePercent = Math.Clamp(settings.OverlayScalePercent, 25, 300);
      BorderThickness = Math.Clamp(settings.OverlayBorderThickness, 1, 8);
      ShowOverlayOnStart = settings.ShowOverlayOnStart;
      HideOverlayOnHover = settings.HideOverlayOnHover;
      HideOverlayFadeAwayMs = settings.HideOverlayFadeAwayMs;
      HideOverlayReappearDelayMs = settings.HideOverlayReappearDelayMs;
      UpdateIntervalMs = settings.UpdateIntervalMs;
      StartWithWindows = settings.StartWithWindows;
      StartMinimized = settings.StartMinimized;
      MinimizeOnClose = settings.MinimizeOnClose;
      SetHotkey(settings.HotkeyModifiers, settings.HotkeyVirtualKey);
      SetMonitorHotkey(settings.MonitorHotkeyModifiers, settings.MonitorHotkeyVirtualKey);
      SetPositionHotkey(settings.PositionHotkeyModifiers, settings.PositionHotkeyVirtualKey);
      LoadColors(settings.Colors);
      LoadOverlayItems(settings.OverlayItems, settings.OverlayItemOrder);
      ErrorMessage = null;
    }
  }
  public AppSettings ToSettings() => new()
  {
    MonitorDeviceName = SelectedMonitor?.DeviceName ?? _requestedMonitorDeviceName,
    DataMonitorDeviceName = SelectedDataMonitor?.DeviceName ?? _requestedDataMonitorDeviceName,
    OverlayCorner = SelectedCorner.Value,
    OverlayCustomX = _customX,
    OverlayCustomY = _customY,
    OverlayCustomPositionSet = _customPositionSet,
    OverlayOpacity = Math.Clamp(OpacityPercent / 100.0, 0.0, 1.0),
    OverlayScalePercent = ScalePercent,
    OverlayBorderThickness = BorderThickness,
    ShowOverlayOnStart = ShowOverlayOnStart,
    HideOverlayOnHover = HideOverlayOnHover,
    HideOverlayFadeAwayMs = HideOverlayFadeAwayMs,
    HideOverlayReappearDelayMs = HideOverlayReappearDelayMs,
    UpdateIntervalMs = _updateIntervalMs,
    StartWithWindows = StartWithWindows,
    StartMinimized = StartMinimized,
    MinimizeOnClose = MinimizeOnClose,
    HotkeyModifiers = HotkeyModifiers,
    HotkeyVirtualKey = HotkeyVirtualKey,
    MonitorHotkeyModifiers = MonitorHotkeyModifiers,
    MonitorHotkeyVirtualKey = MonitorHotkeyVirtualKey,
    PositionHotkeyModifiers = PositionHotkeyModifiers,
    PositionHotkeyVirtualKey = PositionHotkeyVirtualKey,
    Colors = _colors.Clone(),
    OverlayItems = OverlayItems.Where(option => !option.IsColorTarget).ToDictionary(
        option => option.Id,
        option => option.ToSettings(),
        StringComparer.Ordinal),
    OverlayItemOrder = OverlayItems.Select(option => option.Id).ToList()
  };

  private void LoadColors(OverlayColors? colors)
  {
    _colors = (colors ?? new OverlayColors()).Clone();
    _colors.Normalize();
    _preview.ApplyColors(_colors);

    _suppressColorUpdates = true;
    try
    {
      foreach (var option in ColorOptions)
      {
        option.SetHex(_colors.Get(option.Target));
      }
    }
    finally
    {
      _suppressColorUpdates = false;
    }

    SelectedColorOption ??= ColorOptions[0];
    RaisePreviewBrushes();
  }

  public void SetHotkey(uint modifiers, uint virtualKey)
  {
    var changed = _hotkeyModifiers != modifiers || _hotkeyVirtualKey != virtualKey;

    _hotkeyModifiers = modifiers;
    _hotkeyVirtualKey = virtualKey;
    ErrorMessage = null;

    if (changed)
    {
      OnPropertyChanged(nameof(HotkeyModifiers));
      OnPropertyChanged(nameof(HotkeyVirtualKey));
      OnPropertyChanged(nameof(HotkeyText));
      RaiseSettingsChanged(SettingsChangeArea.Hotkeys);
    }
  }

  public void SetMonitorHotkey(uint modifiers, uint virtualKey)
  {
    var changed = _monitorHotkeyModifiers != modifiers || _monitorHotkeyVirtualKey != virtualKey;

    _monitorHotkeyModifiers = modifiers;
    _monitorHotkeyVirtualKey = virtualKey;
    ErrorMessage = null;

    if (changed)
    {
      OnPropertyChanged(nameof(MonitorHotkeyModifiers));
      OnPropertyChanged(nameof(MonitorHotkeyVirtualKey));
      OnPropertyChanged(nameof(MonitorHotkeyText));
      RaiseSettingsChanged(SettingsChangeArea.Hotkeys);
    }
  }

  public void SetPositionHotkey(uint modifiers, uint virtualKey)
  {
    var changed = _positionHotkeyModifiers != modifiers || _positionHotkeyVirtualKey != virtualKey;

    _positionHotkeyModifiers = modifiers;
    _positionHotkeyVirtualKey = virtualKey;
    ErrorMessage = null;

    if (changed)
    {
      OnPropertyChanged(nameof(PositionHotkeyModifiers));
      OnPropertyChanged(nameof(PositionHotkeyVirtualKey));
      OnPropertyChanged(nameof(PositionHotkeyText));
      RaiseSettingsChanged(SettingsChangeArea.Hotkeys);
    }
  }

  /// <summary>
  /// True while <see cref="SuspendApplying"/> scopes are active: property
  /// setters still update bindings, but no apply is triggered. Used for
  /// passive syncs (hotkey-driven selection changes, drag previews,
  /// monitor refresh/reload) where re-applying would loop or persist
  /// transient values.
  /// </summary>
  public bool IsApplyingSuspended => _applySuspensionCount > 0;

  /// <summary>Enters a scope in which settings changes are not applied. Dispose to leave.</summary>
  public IDisposable SuspendApplying()
  {
    _applySuspensionCount++;
    return new ApplySuspension(this);
  }

  private sealed class ApplySuspension(SettingsViewModel owner) : IDisposable
  {
    private bool _disposed;

    public void Dispose()
    {
      if (_disposed)
      {
        return;
      }

      _disposed = true;
      owner._applySuspensionCount--;
    }
  }

  /// <summary>
  /// True while a Start-with-Windows change is being applied in the
  /// background (schtasks.exe); the checkbox is disabled meanwhile.
  /// </summary>
  public bool IsApplyingStartupSetting
  {
    get => _isApplyingStartupSetting;
    set => SetProperty(ref _isApplyingStartupSetting, value);
  }

  /// <summary>Aligns the selected overlay display with an external change, e.g. the monitor-switch hotkey.</summary>
  public void SyncMonitorSelection(AppSettings settings)
  {
    using var _ = SuspendApplying();

    SelectedMonitor = Monitors.FirstOrDefault(m =>
                         string.Equals(m.DeviceName, settings.MonitorDeviceName, StringComparison.OrdinalIgnoreCase))
                     ?? SelectedMonitor;
  }

  /// <summary>Aligns the Start-with-Windows checkbox with an external/background result, without re-applying it.</summary>
  public void SyncStartWithWindows(bool enabled)
  {
    using var _ = SuspendApplying();

    StartWithWindows = enabled;
  }

  /// <summary>Aligns the Show Overlay toggle with the overlay's live visibility, without re-applying it.</summary>
  public void SyncOverlayVisible(bool visible)
  {
    using var _ = SuspendApplying();

    ShowOverlayOnStart = visible;
  }

  /// <summary>Aligns the selected overlay position with an external change, e.g. the position-switch hotkey.</summary>
  public void SyncPositionSelection(AppSettings settings)
  {
    using var _ = SuspendApplying();

    SelectedCorner = Corners.FirstOrDefault(c => c.Value == settings.OverlayCorner) ?? SelectedCorner;
  }

  public void UpdateSnapshot(SystemSnapshot snapshot)
  {
    HardwareStatus = snapshot.HardwareStatus;
    FpsStatus = snapshot.FpsStatus;

    CpuLiveText = JoinParts(
        $"{snapshot.CpuUsagePercent:0}%",
        FormatTemperature(snapshot.CpuTempC),
        FormatClock(snapshot.CpuClockMhz));

    CpuSensorNotice = HardwareDiagnosticsText.CpuSensorNotice(
        snapshot.HardwareDiagnostics, snapshot.CpuClockMhz.HasValue);
    HasCpuSensorNotice = !string.IsNullOrWhiteSpace(CpuSensorNotice);

    GpuLiveText = snapshot.GpuUsagePercent.HasValue || snapshot.GpuTempC.HasValue
        ? $"{FormatPercent(snapshot.GpuUsagePercent)}  ·  {FormatTemperature(snapshot.GpuTempC)}"
        : "--";

    HasRamRow = snapshot.RamTotalGb > 0;
    RamLiveText = snapshot.RamTotalGb > 0
        ? $"{snapshot.RamUsedGb:0.0} / {snapshot.RamTotalGb:0} GB  ·  {snapshot.RamUsagePercent:0}%"
        : string.Empty;

    HasFpsRow = snapshot.FpsCurrent.HasValue;
    FpsLiveText = snapshot.FpsCurrent.HasValue
        ? $"{snapshot.FpsCurrent.Value:0}  ·  AVG {FormatFps(snapshot.FpsAverage)}  ·  1% LOW {FormatFps(snapshot.FpsOnePercentLow)}"
        : string.Empty;

    HasTargetRow = !string.IsNullOrWhiteSpace(snapshot.FpsProcessName);
    TargetLiveText = HasTargetRow ? snapshot.FpsProcessName! : string.Empty;

    HasCpuClockRow = snapshot.CpuClockMhz.HasValue;
    CpuClockLiveText = FormatClock(snapshot.CpuClockMhz);
    HasFrameTimeRow = snapshot.FpsFrameTimeMs.HasValue || snapshot.FpsPointOnePercentLow.HasValue;
    FrameTimeLiveText = JoinParts(
        FormatFrameTime(snapshot.FpsFrameTimeMs),
        snapshot.FpsPointOnePercentLow.HasValue
            ? $"0.1% LOW {FormatFpsValue(snapshot.FpsPointOnePercentLow)}"
            : string.Empty);
    HasPointOnePercentLowRow = snapshot.FpsPointOnePercentLow.HasValue;
    PointOnePercentLowLiveText = FormatFpsValue(snapshot.FpsPointOnePercentLow);
    GpuClockLiveText = FormatClock(snapshot.GpuClockMhz);
    GpuVramLiveText = FormatVram(snapshot.GpuVramUsedMb, snapshot.GpuVramTotalMb);
    GpuVramTempLiveText = FormatTemperature(snapshot.GpuVramTempC);
    GpuFanLiveText = FormatRpm(snapshot.GpuFanRpm);
    RamSpeedLiveText = snapshot.RamSpeedMhz.HasValue ? $"{snapshot.RamSpeedMhz.Value} MHz" : "--";
    HasFanRow = snapshot.FanRpm.HasValue;
    FanLiveText = FormatRpm(snapshot.FanRpm);

    var gpus = snapshot.Gpus ?? Array.Empty<GpuStats>();
    var hasSecondGpu = gpus.Count > 1;
    HasSecondGpu = hasSecondGpu;
    var firstGpu = gpus.Count > 0 ? gpus[0] : null;
    var secondGpu = hasSecondGpu ? gpus[1] : null;
    UpdateGpuItemLabels(gpus);

    if (snapshot.AvailableOverlayItems is not null)
    {
      _availableOverlayItems = snapshot.AvailableOverlayItems;
    }

    RefreshAvailability();

    // Live readings per physical GPU, so multiple GPUs are shown as GPU 1 / GPU 2.
    HasFirstGpu = firstGpu is not null;
    FirstGpuLabel = hasSecondGpu ? "GPU 1" : "GPU";

    var firstUsage = firstGpu?.UsagePercent ?? snapshot.GpuUsagePercent;
    var firstTemp = firstGpu?.TempC ?? snapshot.GpuTempC;
    var firstClock = firstGpu?.ClockMhz ?? snapshot.GpuClockMhz;
    var firstVramUsed = firstGpu?.VramUsedMb ?? snapshot.GpuVramUsedMb;
    var firstVramTotal = firstGpu?.VramTotalMb ?? snapshot.GpuVramTotalMb;
    var firstPower = firstGpu?.PowerW ?? snapshot.GpuPowerW;
    var firstFan = firstGpu?.FanRpm ?? snapshot.GpuFanRpm;

    HasFirstGpuUsage = firstUsage.HasValue;
    FirstGpuUsageLiveText = JoinParts(
        FormatPercent(firstUsage),
        FormatTemperature(firstTemp),
        FormatClock(firstClock));
    HasFirstGpuTemp = firstTemp.HasValue;
    FirstGpuTempLiveText = FormatTemperature(firstTemp);
    HasFirstGpuClock = firstClock.HasValue;
    FirstGpuClockLiveText = FormatClock(firstClock);
    HasFirstGpuVram = firstVramUsed is >= 0 && firstVramTotal is > 0;
    FirstGpuVramLiveText = JoinParts(
        FormatVram(firstVramUsed, firstVramTotal),
        FormatPower(firstPower));
    HasFirstGpuPower = firstPower.HasValue;
    FirstGpuPowerLiveText = FormatPower(firstPower);
    HasFirstGpuFan = firstFan.HasValue;
    FirstGpuFanLiveText = FormatRpm(firstFan);
    HasFirstGpuSummary = HasFirstGpuUsage || HasFirstGpuTemp || HasFirstGpuClock;
    HasFirstGpuMemory = HasFirstGpuVram || HasFirstGpuPower;

    var secondUsage = secondGpu?.UsagePercent;
    var secondTemp = secondGpu?.TempC;
    var secondClock = secondGpu?.ClockMhz;
    var secondVramUsed = secondGpu?.VramUsedMb;
    var secondVramTotal = secondGpu?.VramTotalMb;
    var secondFan = secondGpu?.FanRpm;

    HasSecondGpuUsage = secondUsage.HasValue;
    SecondGpuUsageLiveText = JoinParts(
        FormatPercent(secondUsage),
        FormatTemperature(secondTemp),
        FormatClock(secondClock));
    HasSecondGpuTemp = secondTemp.HasValue;
    SecondGpuTempLiveText = FormatTemperature(secondTemp);
    HasSecondGpuClock = secondClock.HasValue;
    SecondGpuClockLiveText = FormatClock(secondClock);
    HasSecondGpuVram = secondVramUsed is >= 0 && secondVramTotal is > 0;
    SecondGpuVramLiveText = FormatVram(secondVramUsed, secondVramTotal);
    HasSecondGpuFan = secondFan.HasValue;
    SecondGpuFanLiveText = FormatRpm(secondFan);
    HasSecondGpuSummary = HasSecondGpuUsage || HasSecondGpuTemp || HasSecondGpuClock;
    HasSecondGpuMemory = HasSecondGpuVram;

    // PC specs are hardware identity, not a live reading: only assign when the
    // detected hardware actually changes (e.g. first successful sensor read),
    // so the spec bindings stay static through snapshot updates.
    var specOs = !string.IsNullOrWhiteSpace(snapshot.OsName) ? snapshot.OsName! : "--";
    var specSystem = !string.IsNullOrWhiteSpace(snapshot.SystemModel) ? snapshot.SystemModel! : "--";
    var specBaseBoard = !string.IsNullOrWhiteSpace(snapshot.BaseBoard) ? snapshot.BaseBoard! : "--";
    var specBios = !string.IsNullOrWhiteSpace(snapshot.BiosVersion) ? snapshot.BiosVersion! : "--";
    var specCpu = !string.IsNullOrWhiteSpace(snapshot.CpuName) ? snapshot.CpuName! : "--";
    var specGpu = firstGpu is not null && !string.IsNullOrWhiteSpace(firstGpu.Name)
        ? firstGpu.Name
        : !string.IsNullOrWhiteSpace(snapshot.GpuName)
            ? snapshot.GpuName!
            : "--";
    var specSecondGpu = secondGpu is not null && !string.IsNullOrWhiteSpace(secondGpu.Name)
        ? secondGpu.Name
        : "--";
    var specRam = snapshot.RamTotalGb > 0
        ? snapshot.RamSpeedMhz.HasValue
            ? $"{snapshot.RamTotalGb:0} GB  ·  {snapshot.RamSpeedMhz.Value} MHz"
            : $"{snapshot.RamTotalGb:0} GB"
        : "--";

    if (!string.Equals(specOs, _lastSpecOs, StringComparison.Ordinal))
    {
      _lastSpecOs = specOs;
      OsSpecLiveText = specOs;
    }

    if (!string.Equals(specSystem, _lastSpecSystem, StringComparison.Ordinal))
    {
      _lastSpecSystem = specSystem;
      SystemModelLiveText = specSystem;
    }

    if (!string.Equals(specBaseBoard, _lastSpecBaseBoard, StringComparison.Ordinal))
    {
      _lastSpecBaseBoard = specBaseBoard;
      BaseBoardLiveText = specBaseBoard;
    }

    if (!string.Equals(specBios, _lastSpecBios, StringComparison.Ordinal))
    {
      _lastSpecBios = specBios;
      BiosSpecLiveText = specBios;
    }

    if (!string.Equals(specCpu, _lastSpecCpu, StringComparison.Ordinal))
    {
      _lastSpecCpu = specCpu;
      CpuModelLiveText = specCpu;
    }

    if (!string.Equals(specGpu, _lastSpecGpu, StringComparison.Ordinal))
    {
      _lastSpecGpu = specGpu;
      GpuModelLiveText = specGpu;
    }

    if (!string.Equals(specSecondGpu, _lastSpecSecondGpu, StringComparison.Ordinal))
    {
      _lastSpecSecondGpu = specSecondGpu;
      SecondGpuNameLiveText = specSecondGpu;
    }

    if (!string.Equals(specRam, _lastSpecRam, StringComparison.Ordinal))
    {
      _lastSpecRam = specRam;
      RamSpecLiveText = specRam;
    }
  }

  /// <summary>
  /// Adds a bracketed GPU model to the overlay-item checklist labels so each
  /// GPU row states which physical GPU it refers to (e.g. "GPU 2 usage
  /// (iGPU)"). The order matches <see cref="SystemSnapshot.Gpus"/>: index 0 is
  /// the primary/displayed GPU, index 1 the second one.
  /// </summary>
  private void UpdateGpuItemLabels(IReadOnlyList<GpuStats> gpus)
  {
    var firstBracket = gpus.Count > 0 ? FormatGpuBracket(gpus[0]) : string.Empty;
    var secondBracket = gpus.Count > 1
        ? FormatGpuBracket(gpus[1])
        : " (not detected)";

    foreach (var option in OverlayItems)
    {
      if (option.IsColorTarget)
      {
        continue;
      }

      if (option.Id.StartsWith("gpu2.", StringComparison.Ordinal))
      {
        option.SetLabel(option.DefaultLabel + secondBracket);
      }
      else if (IsPrimaryGpuItem(option.Id))
      {
        option.SetLabel(option.DefaultLabel + firstBracket);
      }
      else
      {
        option.SetLabel(option.DefaultLabel);
      }
    }
  }

  private static bool IsPrimaryGpuItem(string id) => id is
      "gpu" or "gpu.temp" or "gpu.clock" or "gpu.vram" or "gpu.vramtemp" or "gpu.power" or "gpu.fan";

  /// <summary>
  /// Applies the latest hardware capability set to the checklist and preview.
  /// Unavailable options stay in the collection (keeping saved order and
  /// style) but are hidden by the view; the selection falls back to an
  /// available option when the current one disappears.
  /// </summary>
  private void RefreshAvailability()
  {
    foreach (var option in OverlayItems)
    {
      if (option.IsColorTarget)
      {
        continue;
      }

      option.SetAvailable(OverlayItemSupport.IsSupported(option.Id, _availableOverlayItems));
    }

    _preview.SetAvailableItems(_availableOverlayItems);

    if (SelectedOverlayItem is { IsAvailable: false })
    {
      var fallback = FirstAvailableOverlayItem();
      if (fallback is not null)
      {
        SelectedOverlayItem = fallback;
      }
    }
  }

  private OverlayItemOption? FirstAvailableOverlayItem() =>
      OverlayItems.FirstOrDefault(o => !o.IsColorTarget && o.IsAvailable && o.Enabled)
      ?? OverlayItems.FirstOrDefault(o => !o.IsColorTarget && o.IsAvailable)
      ?? OverlayItems.FirstOrDefault(o => o.IsAvailable);

  private static string JoinParts(params string[] parts) =>
      string.Join("  ·  ", parts.Where(part => !string.IsNullOrEmpty(part)));

  private static string FormatGpuBracket(GpuStats gpu)
  {
    var model = OverlayViewModel.ShortenGpuModel(gpu.Name);
    return string.IsNullOrWhiteSpace(model) || model == "--"
        ? string.Empty
        : $" ({model})";
  }

  private static string FormatClock(double? mhz) =>
      mhz.HasValue ? $"{mhz.Value / 1000.0:0.00} GHz" : string.Empty;

  private static string FormatRpm(double? rpm) =>
      rpm.HasValue ? $"{rpm.Value:0} RPM" : string.Empty;

  private static string FormatVram(double? usedMb, double? totalMb)
  {
    if (usedMb is not >= 0 || totalMb is not > 0)
    {
      return string.Empty;
    }

    var usedGb = usedMb.Value / 1024.0;
    var totalGb = totalMb.Value / 1024.0;
    var percent = Math.Clamp(usedMb.Value / totalMb.Value * 100.0, 0, 100);
    return $"{usedGb:0.0} / {totalGb:0.0} GB  ·  {percent:0}%";
  }

  private static string FormatPercent(double? value) =>
      value.HasValue ? $"{value.Value:0}%" : string.Empty;

  private static string FormatTemperature(double? value) =>
      value.HasValue ? $"{value.Value:0}°C" : string.Empty;

  private static string FormatFps(double? value) =>
      value.HasValue && value.Value > 0 ? $"{value.Value:0}" : "--";

  private static string FormatFpsValue(double? value) =>
      value.HasValue ? $"{value.Value:0}" : string.Empty;

  private static string FormatFrameTime(double? ms) =>
      ms.HasValue ? $"{ms.Value:0.0} ms" : string.Empty;

  private static string FormatPower(double? watts) =>
      watts.HasValue ? $"{watts.Value:0} W" : string.Empty;
}

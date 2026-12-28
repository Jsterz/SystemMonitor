using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using SystemMonitor.Models;
using Brush = System.Windows.Media.Brush;

namespace SystemMonitor.ViewModels;

public sealed class OverlayViewModel : ObservableObject
{
  private const int FpsHistoryCapacity = 48;
  private const double GraphWidth = 78;
  private const double GraphHeight = 32;
  private const int StaleFpsClearThreshold = 5;

  private readonly List<double> _fpsHistory = new(FpsHistoryCapacity);
  private readonly ObservableCollection<OverlayItemViewModel> _items = new();
  private IReadOnlySet<string>? _availableItems;
  // Last applied item settings/order, kept so the item list can be rebuilt
  // when hardware capabilities change without losing per-item styles.
  private IReadOnlyDictionary<string, OverlayItemSettings> _lastSettings = OverlayItemCatalog.Normalize(null);
  private IReadOnlyList<string>? _lastOrder;
  // Start from an empty snapshot so the first paint uses placeholders ("-")
  // instead of sample values or a partially populated live snapshot.
  private SystemSnapshot _lastSnapshot = new();
  private PointCollection _fpsHistoryPoints = new();

  // Consecutive updates without a usable FPS sample; see UpdateFpsHistory.
  private int _updatesWithoutFps;

  private string _fpsText = "--";
  private string _averageText = "--";
  private string _lowText = "--";
  private string _processLabel = "-";
  private string _cpuUsageText = "--";
  private string _cpuTempText = "--";
  private string _gpuUsageText = "--";
  private string _gpuTempText = "--";
  private string _ramText = "--";
  private double _cpuValue;
  private double _gpuValue;
  private double _ramValue;
  private Brush _fpsBrush = OverlayColors.CreateBrush(OverlayColors.DefaultHeading);
  private Brush _cpuTempBrush = OverlayColors.CreateBrush(OverlayColors.DefaultText);
  private Brush _gpuTempBrush = OverlayColors.CreateBrush(OverlayColors.DefaultText);
  private string _cpuModelText = "--";
  private string _gpuModelText = "--";
  private string _ramModelText = "--";
  private bool _hasFps;
  private double? _cpuTempC;
  private double? _gpuTempC;

  // Last raw inputs for the model texts above: hardware names and RAM
  // speed never change at runtime, so the Split/Join/Replace-based
  // shorteners re-run only when an input actually differs.
  private string? _lastCpuName;
  private string? _lastGpuName;
  private bool _lastGpuIsIntegrated;
  private int? _lastRamSpeedMhz;

  // Palette brushes, refreshed from settings by ApplyColors.
  private Brush _backgroundBrush = OverlayColors.CreateBrush(OverlayColors.DefaultBackground);
  private Brush _borderBrush = OverlayColors.CreateBrush(OverlayColors.DefaultBorder);
  private Brush _headingBrush = OverlayColors.CreateBrush(OverlayColors.DefaultHeading);
  private Brush _valueBrush = OverlayColors.CreateBrush(OverlayColors.DefaultText);
  private Brush _accentBrush = OverlayColors.CreateBrush(OverlayColors.DefaultAccent);
  private Brush _cpuBarBrush = OverlayColors.CreateBrush(OverlayColors.DefaultCpuBar);
  private Brush _gpuBarBrush = OverlayColors.CreateBrush(OverlayColors.DefaultGpuBar);
  private Brush _ramBarBrush = OverlayColors.CreateBrush(OverlayColors.DefaultRamBar);
  private Brush _graphBrush = OverlayColors.CreateBrush(OverlayColors.DefaultGraph);
  private Brush _barsAndGraphBrush = OverlayColors.CreateBrush(OverlayColors.DefaultBarsAndGraph);
  private Brush _warmBrush = OverlayColors.CreateBrush(OverlayColors.DefaultWarm);
  private Brush _hotBrush = OverlayColors.CreateBrush(OverlayColors.DefaultHot);
  private Brush _panelBrush = OverlayColors.CreateBrush(OverlayColors.DefaultBarsAndGraph);
  private Brush _barTrackBrush = OverlayColors.CreateBrush(OverlayColors.DefaultBarsAndGraph);

  public OverlayViewModel()
  {
    ApplyColors(new OverlayColors());
    // Build the full item set up front so the first paint already has the
    // mockup's layout, with "-" placeholders for unavailable values.
    ApplyItems(null, null);
  }

  /// <summary>Enabled overlay items in catalogue (display) order.</summary>
  public ObservableCollection<OverlayItemViewModel> Items => _items;

  /// <summary>
  /// Rebuilds the enabled item list and applies each item's per-item font
  /// style. Used by both the overlay window and the Customize preview.
  /// Items unsupported by the current hardware capabilities are omitted.
  /// </summary>
  public void ApplyItems(IReadOnlyDictionary<string, OverlayItemSettings>? settings, IReadOnlyList<string>? order = null)
  {
    _lastSettings = OverlayItemCatalog.Normalize(settings);
    _lastOrder = order;
    RebuildItems();
  }

  private void RebuildItems()
  {
    _items.Clear();

    foreach (var definition in OverlayItemCatalog.GetOrderedDefinitions(_lastOrder))
    {
      if (!_lastSettings[definition.Id].Enabled ||
          !OverlayItemSupport.IsSupported(definition.Id, _availableItems))
      {
        continue;
      }

      var item = new OverlayItemViewModel(definition, _lastSettings[definition.Id]);
      _items.Add(item);
    }

    UpdateItemPalettes();
    UpdateItemValues(_lastSnapshot);
  }

  private bool CapabilitiesChanged(IReadOnlySet<string>? next)
  {
    if (ReferenceEquals(_availableItems, next))
    {
      return false;
    }

    if (_availableItems is null || next is null)
    {
      return true;
    }

    return !_availableItems.SetEquals(next);
  }

  /// <summary>Feeds sample values into the preview model (including a shaped FPS sparkline).</summary>
  public void LoadSample()
  {
    _fpsHistory.Clear();
    _updatesWithoutFps = 0;

    // A full-width sample series with realistic frame-rate fluctuation so the
    // mockup graph reads as a real chart rather than a short tail segment.
    foreach (var value in new double[]
    {
      138, 141, 144, 146, 143, 139, 136, 140,
      145, 148, 151, 149, 146, 142, 139, 137,
      141, 145, 147, 150, 152, 149, 145, 141,
      138, 140, 144, 147, 149, 146, 143, 139,
      136, 139, 142, 145, 148, 150, 147, 143,
      140, 142, 144, 146, 143, 140, 142, 144
    })
    {
      _fpsHistory.Add(value);
    }

    FpsHistoryPoints = BuildFpsHistoryPoints();
    Update(CreateSampleSnapshot());
  }

  public static SystemSnapshot CreateSampleSnapshot() => new()
  {
    CpuUsagePercent = 42,
    CpuTempC = 65,
    CpuClockMhz = 4850,
    CpuName = "AMD Ryzen 7 9800X3D",
    GpuUsagePercent = 58,
    GpuTempC = 54,
    GpuClockMhz = 2640,
    GpuVramUsedMb = 8420,
    GpuVramTotalMb = 16303,
    GpuVramTempC = 68,
    GpuFanRpm = 1420,
    GpuName = "NVIDIA GeForce RTX 5070 Ti",
    GpuIsIntegrated = false,
    FanRpm = 1180,
    RamUsedGb = 18.2,
    RamTotalGb = 32,
    RamSpeedMhz = 6000,
    FpsCurrent = 144,
    FpsAverage = 140,
    FpsOnePercentLow = 96,
    FpsFrameTimeMs = 6.9,
    FpsPointOnePercentLow = 84,
    GpuPowerW = 210,
    FpsProcessName = "game.exe",
    HardwareStatus = "Hardware sensors connected.",
    FpsStatus = "FPS capture active.",
    AvailableOverlayItems = OverlayItemSupport.AllItemIds,
    Gpus = new[]
    {
      new GpuStats("NVIDIA GeForce RTX 5070 Ti", false, 58, 54, 2640, 8420, 16303, 1420, PowerW: 210),
      new GpuStats("AMD Radeon(TM) Graphics", true, 12, 48, 1800, 512, 2048, null)
    }
  };

  public string FpsText
  {
    get => _fpsText;
    private set => SetProperty(ref _fpsText, value);
  }

  /// <summary>Recent FPS samples rendered as a small sparkline next to the counter.</summary>
  public PointCollection FpsHistoryPoints
  {
    get => _fpsHistoryPoints;
    private set => SetProperty(ref _fpsHistoryPoints, value);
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

  public string ProcessLabel
  {
    get => _processLabel;
    private set => SetProperty(ref _processLabel, value);
  }

  public string CpuUsageText
  {
    get => _cpuUsageText;
    private set => SetProperty(ref _cpuUsageText, value);
  }

  public string CpuTempText
  {
    get => _cpuTempText;
    private set => SetProperty(ref _cpuTempText, value);
  }

  public string GpuUsageText
  {
    get => _gpuUsageText;
    private set => SetProperty(ref _gpuUsageText, value);
  }

  public string GpuTempText
  {
    get => _gpuTempText;
    private set => SetProperty(ref _gpuTempText, value);
  }

  public string RamText
  {
    get => _ramText;
    private set => SetProperty(ref _ramText, value);
  }

  public double CpuValue
  {
    get => _cpuValue;
    private set => SetProperty(ref _cpuValue, value);
  }

  public double GpuValue
  {
    get => _gpuValue;
    private set => SetProperty(ref _gpuValue, value);
  }

  public double RamValue
  {
    get => _ramValue;
    private set => SetProperty(ref _ramValue, value);
  }

  public Brush FpsBrush
  {
    get => _fpsBrush;
    private set => SetProperty(ref _fpsBrush, value);
  }

  public Brush CpuTempBrush
  {
    get => _cpuTempBrush;
    private set => SetProperty(ref _cpuTempBrush, value);
  }

  public Brush GpuTempBrush
  {
    get => _gpuTempBrush;
    private set => SetProperty(ref _gpuTempBrush, value);
  }

  /// <summary>Short CPU model (e.g. "9800X3D") shown under the CPU label.</summary>
  public string CpuModelText
  {
    get => _cpuModelText;
    private set => SetProperty(ref _cpuModelText, value);
  }

  /// <summary>
  /// Short GPU model (e.g. "RTX5070Ti") shown under the GPU label, or "iGPU"
  /// when the displayed GPU is the integrated one.
  /// </summary>
  public string GpuModelText
  {
    get => _gpuModelText;
    private set => SetProperty(ref _gpuModelText, value);
  }

  /// <summary>RAM speed (e.g. "6000MHz") shown under the RAM label.</summary>
  public string RamModelText
  {
    get => _ramModelText;
    private set => SetProperty(ref _ramModelText, value);
  }

  public Brush BackgroundBrush => _backgroundBrush;

  public Brush BorderBrush => _borderBrush;

  public Brush HeadingBrush => _headingBrush;

  public Brush ValueBrush => _valueBrush;

  public Brush CpuBarBrush => _cpuBarBrush;

  public Brush GpuBarBrush => _gpuBarBrush;

  public Brush RamBarBrush => _ramBarBrush;

  public Brush GraphBrush => _graphBrush;

  public Brush PanelBrush => _panelBrush;

  public Brush BarTrackBrush => _barTrackBrush;

  public void ApplyColors(OverlayColors? colors)
  {
    var palette = (colors ?? new OverlayColors()).Clone();
    palette.Normalize();

    _backgroundBrush = OverlayColors.CreateBrush(palette.Background);
    _borderBrush = OverlayColors.CreateBrush(palette.Border);
    _headingBrush = OverlayColors.CreateBrush(palette.Heading);
    _valueBrush = OverlayColors.CreateBrush(palette.Text);
    _accentBrush = OverlayColors.CreateBrush(palette.Accent);
    _cpuBarBrush = OverlayColors.CreateBrush(palette.CpuBar);
    _gpuBarBrush = OverlayColors.CreateBrush(palette.GpuBar);
    _ramBarBrush = OverlayColors.CreateBrush(palette.RamBar);
    _graphBrush = OverlayColors.CreateBrush(palette.Graph);
    _barsAndGraphBrush = OverlayColors.CreateBrush(palette.BarsAndGraph);
    _warmBrush = OverlayColors.CreateBrush(palette.Warm);
    _hotBrush = OverlayColors.CreateBrush(palette.Hot);

    _panelBrush = _barsAndGraphBrush;
    _barTrackBrush = _barsAndGraphBrush;

    OnPropertyChanged(nameof(BackgroundBrush));
    OnPropertyChanged(nameof(BorderBrush));
    OnPropertyChanged(nameof(HeadingBrush));
    OnPropertyChanged(nameof(ValueBrush));
    OnPropertyChanged(nameof(CpuBarBrush));
    OnPropertyChanged(nameof(GpuBarBrush));
    OnPropertyChanged(nameof(RamBarBrush));
    OnPropertyChanged(nameof(GraphBrush));
    OnPropertyChanged(nameof(PanelBrush));
    OnPropertyChanged(nameof(BarTrackBrush));

    CpuTempBrush = TemperatureBrush(_cpuTempC);
    GpuTempBrush = TemperatureBrush(_gpuTempC);
    FpsBrush = _hasFps ? _accentBrush : _headingBrush;

    UpdateItemPalettes();
    UpdateItemValues(_lastSnapshot);
  }

  private void UpdateItemPalettes()
  {
    foreach (var item in _items)
    {
      item.ApplyPalette(
          _headingBrush,
          _valueBrush,
          _accentBrush,
          _cpuBarBrush,
          _gpuBarBrush,
          _ramBarBrush,
          _graphBrush,
          _panelBrush,
          _barTrackBrush);
    }
  }

  public bool Update(SystemSnapshot snapshot)
  {
    var hasFps = snapshot.FpsCurrent.HasValue;

    FpsText = FormatFps(snapshot.FpsCurrent);
    UpdateFpsHistory(snapshot.FpsCurrent);
    AverageText = FormatFps(snapshot.FpsAverage);
    LowText = FormatFps(snapshot.FpsOnePercentLow);

    _hasFps = hasFps;
    FpsBrush = hasFps ? _accentBrush : _headingBrush;

    ProcessLabel = !string.IsNullOrWhiteSpace(snapshot.FpsProcessName)
        ? snapshot.FpsProcessName
        : hasFps
            ? "presenting app"
            : snapshot.FpsStatus.Contains("administrator", StringComparison.OrdinalIgnoreCase)
                ? "FPS needs admin"
                : "-";

    CpuUsageText = $"{snapshot.CpuUsagePercent:0}%";
    CpuTempText = FormatTemperature(snapshot.CpuTempC);
    _cpuTempC = snapshot.CpuTempC;
    CpuTempBrush = TemperatureBrush(_cpuTempC);
    CpuValue = snapshot.CpuUsagePercent;

    if (!string.Equals(snapshot.CpuName, _lastCpuName, StringComparison.Ordinal))
    {
      _lastCpuName = snapshot.CpuName;
      CpuModelText = ShortenCpuModel(snapshot.CpuName);
    }

    GpuUsageText = snapshot.GpuUsagePercent.HasValue
        ? $"{snapshot.GpuUsagePercent.Value:0}%"
        : string.Empty;
    GpuTempText = FormatTemperature(snapshot.GpuTempC);
    _gpuTempC = snapshot.GpuTempC;
    GpuTempBrush = TemperatureBrush(_gpuTempC);
    GpuValue = snapshot.GpuUsagePercent ?? 0;

    if (!string.Equals(snapshot.GpuName, _lastGpuName, StringComparison.Ordinal) ||
        snapshot.GpuIsIntegrated != _lastGpuIsIntegrated)
    {
      _lastGpuName = snapshot.GpuName;
      _lastGpuIsIntegrated = snapshot.GpuIsIntegrated;
      // Name the integrated GPU as such instead of the discrete card's
      // model (or "--" for model-less names like "Intel(R) Graphics").
      GpuModelText = snapshot.GpuIsIntegrated ? "iGPU" : ShortenGpuModel(snapshot.GpuName);
    }

    RamText = snapshot.RamTotalGb > 0
        ? $"{snapshot.RamUsedGb:0.0} / {snapshot.RamTotalGb:0} GB"
        : string.Empty;
    RamValue = snapshot.RamUsagePercent;

    if (snapshot.RamSpeedMhz != _lastRamSpeedMhz)
    {
      _lastRamSpeedMhz = snapshot.RamSpeedMhz;
      RamModelText = FormatRamModelText(snapshot.RamSpeedMhz);
    }

    _lastSnapshot = snapshot;

    if (snapshot.AvailableOverlayItems is not null &&
        CapabilitiesChanged(snapshot.AvailableOverlayItems))
    {
      _availableItems = snapshot.AvailableOverlayItems;
      RebuildItems();
      return true;
    }

    UpdateItemValues(snapshot);
    return false;
  }

  /// <summary>
  /// Updates the capability set used to decide which items are supported and
  /// rebuilds the item list so unsupported items are omitted (and restored
  /// with their styles when they become supported again).
  /// </summary>
  public void SetAvailableItems(IReadOnlySet<string>? ids)
  {
    if (CapabilitiesChanged(ids))
    {
      _availableItems = ids;
      RebuildItems();
      return;
    }

    _availableItems = ids;
    UpdateItemValues(_lastSnapshot);
  }

  private void UpdateItemValues(SystemSnapshot snapshot)
  {
    if (_items.Count == 0)
    {
      return;
    }

    var gpus = snapshot.Gpus ?? Array.Empty<GpuStats>();
    var hasSecondGpu = gpus.Count > 1;
    var gpu2 = hasSecondGpu ? gpus[1] : null;

    foreach (var item in _items)
    {
      item.SetSupported(OverlayItemSupport.IsSupported(item.Id, _availableItems));
      item.ResetValueBrush(_valueBrush);

      switch (item.Id)
      {
        case "fps":
          item.SetFps(FpsText, AverageText, LowText, FpsHistoryPoints, FpsBrush);
          break;

        case "cpu":
          item.SetBarRow(
              CpuModelText,
              CpuUsageText,
              _valueBrush,
              CpuValue);
          break;

        case "gpu":
          item.SetBarRow(
              GpuModelText,
              GpuUsageText,
              _valueBrush,
              GpuValue);
          break;

        case "ram":
          item.SetBarRow(
              RamModelText,
              snapshot.RamTotalGb > 0 ? $"{RamValue:0}%" : string.Empty,
              _valueBrush,
              RamValue);
          break;

        case "target":
          item.SetValue(ProcessLabel, _valueBrush, _valueBrush);
          break;

        case "fps.frametime":
          item.SetValue(FormatFrameTime(snapshot.FpsFrameTimeMs), _valueBrush, _valueBrush);
          break;

        case "fps.low01":
          item.SetValue(FormatFps(snapshot.FpsPointOnePercentLow), _valueBrush, _valueBrush);
          break;

        case "cpu.temp":
          item.SetValue(CpuTempText, TemperatureBrush(snapshot.CpuTempC), _valueBrush);
          break;

        case "cpu.clock":
          item.SetValue(FormatClock(snapshot.CpuClockMhz), _valueBrush, _valueBrush);
          break;

        case "fan":
          item.SetValue(FormatRpm(snapshot.FanRpm), _valueBrush, _valueBrush);
          break;

        case "gpu.temp":
          item.SetValue(GpuTempText, TemperatureBrush(snapshot.GpuTempC), _valueBrush);
          break;

        case "gpu.clock":
          item.SetValue(FormatClock(snapshot.GpuClockMhz), _valueBrush, _valueBrush);
          break;

        case "gpu.vram":
          var vramPercent = VramPercentOrNull(snapshot.GpuVramUsedMb, snapshot.GpuVramTotalMb);
          item.SetBarRow(
              GpuModelText,
              FormatPercent(vramPercent),
              _valueBrush,
              vramPercent ?? 0);
          break;

        case "gpu.vramtemp":
          item.SetValue(
              FormatTemperature(snapshot.GpuVramTempC),
              TemperatureBrush(snapshot.GpuVramTempC),
              _valueBrush);
          break;

        case "gpu.fan":
          item.SetValue(FormatRpm(snapshot.GpuFanRpm), _valueBrush, _valueBrush);
          break;

        case "gpu.power":
          item.SetValue(FormatPower(snapshot.GpuPowerW), _valueBrush, _valueBrush);
          break;

        case "gpu2.usage":
          item.SetBarRow(
              gpu2 is null ? string.Empty : ShortenGpuModel(gpu2.Name),
              gpu2?.UsagePercent is { } u2 ? $"{u2:0}%" : string.Empty,
              _valueBrush,
              gpu2?.UsagePercent ?? 0);
          break;

        case "gpu2.temp":
          item.SetValue(
              FormatTemperature(gpu2?.TempC),
              TemperatureBrush(gpu2?.TempC),
              _valueBrush);
          break;

        case "gpu2.clock":
          item.SetValue(FormatClock(gpu2?.ClockMhz), _valueBrush, _valueBrush);
          break;

        case "gpu2.vram":
          var vram2Percent = VramPercentOrNull(gpu2?.VramUsedMb, gpu2?.VramTotalMb);
          item.SetBarRow(
              gpu2 is null ? string.Empty : ShortenGpuModel(gpu2.Name),
              FormatPercent(vram2Percent),
              _valueBrush,
              vram2Percent ?? 0);
          break;

        case "gpu2.fan":
          item.SetValue(FormatRpm(gpu2?.FanRpm), _valueBrush, _valueBrush);
          break;
      }
    }

    var numberGpuRows = OverlayItemSupport.ShouldNumberGpuRows(
        _items.Where(i => i.IsSupported).Select(i => i.Id));

    foreach (var item in _items)
    {
      var isGpu = OverlayItemSupport.IsGpuPrimary(item.Id) ||
          OverlayItemSupport.IsGpuSecondary(item.Id);
      item.SetRowLabelOverride(
          isGpu && numberGpuRows ? OverlayItemSupport.NumberedRowLabel(item.Id) : null);
    }
  }

  private static string FormatClock(double? mhz) =>
      mhz.HasValue ? $"{mhz.Value / 1000.0:0.00} GHz" : string.Empty;

  private static string FormatRpm(double? rpm) =>
      rpm.HasValue ? $"{rpm.Value:0} RPM" : string.Empty;

  private static string FormatPercent(double? percent) =>
      percent.HasValue ? $"{percent.Value:0}%" : string.Empty;

  private static string FormatFrameTime(double? ms) =>
      ms.HasValue ? $"{ms.Value:0.0} ms" : string.Empty;

  private static string FormatPower(double? watts) =>
      watts.HasValue ? $"{watts.Value:0} W" : string.Empty;

  private static double? VramPercentOrNull(double? usedMb, double? totalMb) =>
      usedMb is >= 0 && totalMb is > 0
          ? Math.Clamp(usedMb.Value / totalMb.Value * 100.0, 0, 100)
          : null;

  private static string FormatFps(double? value) =>
      value.HasValue ? $"{value.Value:0}" : string.Empty;

  private void UpdateFpsHistory(double? fps)
  {
    if (fps is > 0)
    {
      _updatesWithoutFps = 0;

      if (_fpsHistory.Count == FpsHistoryCapacity)
      {
        _fpsHistory.RemoveAt(0);
      }

      _fpsHistory.Add(fps.Value);
      FpsHistoryPoints = BuildFpsHistoryPoints();
      return;
    }

    // No usable sample and nothing appended: leave the sparkline as it
    // is — rebuilding the points would re-render the polyline for
    // nothing, every second, for as long as no game presents.
    _updatesWithoutFps++;

    if (_updatesWithoutFps >= StaleFpsClearThreshold && _fpsHistory.Count > 0)
    {
      // The samples went stale (target closed): drop the graph instead
      // of drawing the last moments forever.
      ClearFpsHistory();
    }
  }

  /// <summary>
  /// Drops the FPS sparkline history, e.g. when the measured display
  /// changes and the old samples no longer describe the new target.
  /// </summary>
  public void ClearFpsHistory()
  {
    _updatesWithoutFps = 0;
    _fpsHistory.Clear();

    if (_fpsHistoryPoints.Count > 0)
    {
      FpsHistoryPoints = new PointCollection();
    }
  }

  private PointCollection BuildFpsHistoryPoints()
  {
    if (_fpsHistory.Count == 0)
    {
      return new PointCollection();
    }

    // Fit the series to the graph height (with a little padding) so the line
    // uses the full chart area instead of hugging the top edge.
    var min = _fpsHistory.Min();
    var max = _fpsHistory.Max();
    var span = max - min;
    if (span < 1.0)
    {
      span = Math.Max(10.0, max * 0.1);
      min = Math.Max(0.0, max - span / 2.0);
      max = min + span;
    }
    else
    {
      var padding = span * 0.15;
      min = Math.Max(0.0, min - padding);
      max += padding;
    }

    var range = Math.Max(1.0, max - min);
    var step = GraphWidth / (FpsHistoryCapacity - 1);
    var startX = GraphWidth - (_fpsHistory.Count - 1) * step;
    var points = new PointCollection(_fpsHistory.Count);

    for (var i = 0; i < _fpsHistory.Count; i++)
    {
      var ratio = Math.Clamp((_fpsHistory[i] - min) / range, 0.0, 1.0);
      var x = startX + i * step;
      var y = GraphHeight - 1 - ratio * (GraphHeight - 2);
      points.Add(new Point(x, y));
    }

    points.Freeze();
    return points;
  }

  private static string FormatTemperature(double? value) =>
      value.HasValue ? $"{value.Value:0}°C" : string.Empty;

  private static string FormatRamModelText(int? speedMhz) =>
      speedMhz is > 0 ? $"{speedMhz}MHz" : string.Empty;

  /// <summary>
  /// Shortens a CPU name to its model number for the line under the CPU
  /// label: "AMD Ryzen 7 9800X3D" becomes "9800X3D" and
  /// "Intel Core i9-14900K" becomes "i9-14900K".
  /// </summary>
  internal static string ShortenCpuModel(string? name)
  {
    var model = CleanHardwareName(name);
    if (model.Length == 0)
    {
      return "--";
    }

    model = RemovePrefix(model, "AMD ");
    model = RemovePrefix(model, "Intel ");

    if (model.StartsWith("Ryzen ", StringComparison.OrdinalIgnoreCase))
    {
      model = RemovePrefix(model, "Ryzen ");
      model = RemovePrefix(model, "Threadripper ");
      model = RemovePrefix(model, "PRO ");

      // Drop the single-digit tier ("Ryzen 7 9800X3D" -> "9800X3D").
      if (model.Length >= 2 && model[1] == ' ' && model[0] is '3' or '5' or '7' or '9')
      {
        model = model[2..].TrimStart();
      }

      model = RemovePrefix(model, "PRO ");
    }
    else if (model.StartsWith("Threadripper ", StringComparison.OrdinalIgnoreCase))
    {
      model = RemovePrefix(model, "Threadripper ");
      model = RemovePrefix(model, "PRO ");
    }
    else if (model.StartsWith("EPYC ", StringComparison.OrdinalIgnoreCase))
    {
      model = RemovePrefix(model, "EPYC ");
    }
    else if (model.StartsWith("Core ", StringComparison.OrdinalIgnoreCase))
    {
      model = RemovePrefix(model, "Core ");
    }
    else if (model.StartsWith("Pentium ", StringComparison.OrdinalIgnoreCase))
    {
      model = RemovePrefix(model, "Pentium ");
      model = RemovePrefix(model, "Gold ");
      model = RemovePrefix(model, "Silver ");
    }
    else if (model.StartsWith("Celeron ", StringComparison.OrdinalIgnoreCase))
    {
      model = RemovePrefix(model, "Celeron ");
    }
    else if (model.StartsWith("Athlon ", StringComparison.OrdinalIgnoreCase))
    {
      model = RemovePrefix(model, "Athlon ");
    }

    var compact = model.Replace(" ", string.Empty, StringComparison.Ordinal);
    return compact.Length == 0 ? "--" : compact;
  }

  /// <summary>
  /// Shortens a GPU name to its model for the line under the GPU label:
  /// "NVIDIA GeForce RTX 5070 Ti" becomes "RTX5070Ti" and
  /// "Intel UHD Graphics 770" becomes "UHD770". Integrated graphics with no
  /// model in the name ("Intel(R) Graphics", "AMD Radeon Graphics") become
  /// "iGPU" instead of an empty "--".
  /// </summary>
  internal static string ShortenGpuModel(string? name)
  {
    var model = CleanHardwareName(name);
    if (model.Length == 0)
    {
      return "--";
    }

    model = RemovePrefix(model, "NVIDIA ");
    model = RemovePrefix(model, "AMD ");
    model = RemovePrefix(model, "Intel ");
    model = RemovePrefix(model, "GeForce ");

    var isRadeonGraphics = model.Equals("Radeon Graphics", StringComparison.OrdinalIgnoreCase);

    if (model.StartsWith("Radeon ", StringComparison.OrdinalIgnoreCase))
    {
      // Keep what follows: "RX 7900 XTX" from a discrete card, or
      // "Vega 8" from an integrated one.
      model = model["Radeon ".Length..].TrimStart();
    }

    if (isRadeonGraphics)
    {
      return "iGPU";
    }

    // Drop the generic "Graphics" token ("UHD Graphics 770" -> "UHD770").
    var tokens = model
        .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
        .Where(token => !token.Equals("Graphics", StringComparison.OrdinalIgnoreCase));
    var compact = string.Concat(tokens);
    // Nothing left means the name was only a vendor plus "Graphics" (e.g.
    // "Intel(R) Graphics"): there is no model to show, so label the
    // integrated GPU itself.
    return compact.Length == 0 ? "iGPU" : compact;
  }

  private static string CleanHardwareName(string? name)
  {
    if (string.IsNullOrWhiteSpace(name))
    {
      return string.Empty;
    }

    var cleaned = name
        .Replace("(R)", string.Empty, StringComparison.OrdinalIgnoreCase)
        .Replace("(TM)", string.Empty, StringComparison.OrdinalIgnoreCase)
        .Replace("®", string.Empty, StringComparison.Ordinal)
        .Replace("™", string.Empty, StringComparison.Ordinal);

    return string.Join(
        " ",
        cleaned.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
  }

  private static string RemovePrefix(string value, string prefix) =>
      value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
          ? value[prefix.Length..].TrimStart()
          : value;

  private Brush TemperatureBrush(double? value)
  {
    if (!value.HasValue)
    {
      return _headingBrush;
    }

    return value.Value switch
    {
      >= 85 => _hotBrush,
      >= 72 => _warmBrush,
      _ => _valueBrush
    };
  }
}

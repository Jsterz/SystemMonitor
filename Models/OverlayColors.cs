using System.Windows.Media;

namespace SystemMonitor.Models;

public enum OverlayColorTarget
{
  Background,
  Border,
  Heading,
  Text,
  Accent,
  CpuBar,
  GpuBar,
  RamBar,
  Graph,
  BarsAndGraph,
  Warm,
  Hot
}

/// <summary>
/// Colours used by the overlay. Values are stored as hex strings so they can be
/// edited in the settings window and serialized directly to SystemMonitor.json.
/// </summary>
public sealed class OverlayColors
{
  public const string DefaultBackground = "#E6000000";
  public const string DefaultBorder = "#4DFFFFFF";
  public const string DefaultHeading = "#7E8796";
  public const string DefaultText = "#EEF1F6";
  public const string DefaultAccent = "#4ADE80";
  public const string DefaultCpuBar = "#EEF1F6";
  public const string DefaultGpuBar = "#EEF1F6";
  public const string DefaultRamBar = "#EEF1F6";
  public const string DefaultGraph = "#EEF1F6";
  public const string DefaultWarm = "#FBBF24";
  public const string DefaultHot = "#F87171";

  /// <summary>
  /// Background of the FPS graph panel and the unfilled part of the
  /// CPU/GPU/RAM bars (semi-transparent).
  /// </summary>
  public const string DefaultBarsAndGraph = "#33FFFFFF";

  public string Background { get; set; } = DefaultBackground;

  public string Border { get; set; } = DefaultBorder;

  /// <summary>Labels, units and header text.</summary>
  public string Heading { get; set; } = DefaultHeading;

  /// <summary>Values such as usage, temperature, average, 1% low and target process name.</summary>
  public string Text { get; set; } = DefaultText;

  /// <summary>FPS counter and header indicator dot.</summary>
  public string Accent { get; set; } = DefaultAccent;

  public string CpuBar { get; set; } = DefaultCpuBar;

  public string GpuBar { get; set; } = DefaultGpuBar;

  public string RamBar { get; set; } = DefaultRamBar;

  /// <summary>FPS sparkline.</summary>
  public string Graph { get; set; } = DefaultGraph;

  /// <summary>FPS graph panel and bar track backgrounds.</summary>
  public string BarsAndGraph { get; set; } = DefaultBarsAndGraph;

  /// <summary>Temperature colour at 72 °C and above.</summary>
  public string Warm { get; set; } = DefaultWarm;

  /// <summary>Temperature colour at 85 °C and above.</summary>
  public string Hot { get; set; } = DefaultHot;

  public OverlayColors Clone() => new()
  {
    Background = Background,
    Border = Border,
    Heading = Heading,
    Text = Text,
    Accent = Accent,
    CpuBar = CpuBar,
    GpuBar = GpuBar,
    RamBar = RamBar,
    Graph = Graph,
    BarsAndGraph = BarsAndGraph,
    Warm = Warm,
    Hot = Hot
  };

  public override bool Equals(object? obj) =>
      obj is OverlayColors other &&
      Background == other.Background &&
      Border == other.Border &&
      Heading == other.Heading &&
      Text == other.Text &&
      Accent == other.Accent &&
      CpuBar == other.CpuBar &&
      GpuBar == other.GpuBar &&
      RamBar == other.RamBar &&
      Graph == other.Graph &&
      BarsAndGraph == other.BarsAndGraph &&
      Warm == other.Warm &&
      Hot == other.Hot;

  public override int GetHashCode() => HashCode.Combine(
      HashCode.Combine(Background, Border, Heading, Text, Accent, CpuBar),
      HashCode.Combine(GpuBar, RamBar, Graph, BarsAndGraph, Warm, Hot));

  public void Normalize()
  {
    Background = Normalize(Background, DefaultBackground);
    Border = Normalize(Border, DefaultBorder);
    Heading = Normalize(Heading, DefaultHeading);
    Text = Normalize(Text, DefaultText);
    Accent = Normalize(Accent, DefaultAccent);
    CpuBar = Normalize(CpuBar, DefaultCpuBar);
    GpuBar = Normalize(GpuBar, DefaultGpuBar);
    RamBar = Normalize(RamBar, DefaultRamBar);
    Graph = Normalize(Graph, DefaultGraph);
    BarsAndGraph = Normalize(BarsAndGraph, DefaultBarsAndGraph);
    Warm = Normalize(Warm, DefaultWarm);
    Hot = Normalize(Hot, DefaultHot);
  }

  public string Get(OverlayColorTarget target) => target switch
  {
    OverlayColorTarget.Background => Background,
    OverlayColorTarget.Border => Border,
    OverlayColorTarget.Heading => Heading,
    OverlayColorTarget.Text => Text,
    OverlayColorTarget.Accent => Accent,
    OverlayColorTarget.CpuBar => CpuBar,
    OverlayColorTarget.GpuBar => GpuBar,
    OverlayColorTarget.RamBar => RamBar,
    OverlayColorTarget.Graph => Graph,
    OverlayColorTarget.BarsAndGraph => BarsAndGraph,
    OverlayColorTarget.Warm => Warm,
    OverlayColorTarget.Hot => Hot,
    _ => DefaultText
  };

  public void Set(OverlayColorTarget target, string value)
  {
    switch (target)
    {
      case OverlayColorTarget.Background:
        Background = value;
        break;
      case OverlayColorTarget.Border:
        Border = value;
        break;
      case OverlayColorTarget.Heading:
        Heading = value;
        break;
      case OverlayColorTarget.Text:
        Text = value;
        break;
      case OverlayColorTarget.Accent:
        Accent = value;
        break;
      case OverlayColorTarget.CpuBar:
        CpuBar = value;
        break;
      case OverlayColorTarget.GpuBar:
        GpuBar = value;
        break;
      case OverlayColorTarget.RamBar:
        RamBar = value;
        break;
      case OverlayColorTarget.Graph:
        Graph = value;
        break;
      case OverlayColorTarget.BarsAndGraph:
        BarsAndGraph = value;
        break;
      case OverlayColorTarget.Warm:
        Warm = value;
        break;
      case OverlayColorTarget.Hot:
        Hot = value;
        break;
    }
  }

  public static bool TryNormalizeHex(string? value, out string normalized) =>
      TryNormalizeHex(value, out normalized, out _);

  public static SolidColorBrush CreateBrush(string hex)
  {
    var color = TryNormalizeHex(hex, out _, out var parsed)
        ? parsed
        : Colors.White;

    var brush = new SolidColorBrush(color);
    brush.Freeze();
    return brush;
  }

  private static string Normalize(string? value, string fallback) =>
      TryNormalizeHex(value, out var normalized) ? normalized : fallback;

  /// <summary>
  /// Core parse: validates the hex text and parses the colour once, so
  /// callers get the normalized string and the <see cref="Color"/> from a
  /// single <see cref="ColorConverter"/> pass.
  /// </summary>
  private static bool TryNormalizeHex(string? value, out string normalized, out Color color)
  {
    normalized = string.Empty;
    color = default;

    if (string.IsNullOrWhiteSpace(value))
    {
      return false;
    }

    var text = value.Trim();

    if (!text.StartsWith('#'))
    {
      text = "#" + text;
    }

    if (text.Length is not (7 or 9))
    {
      return false;
    }

    for (var i = 1; i < text.Length; i++)
    {
      if (!Uri.IsHexDigit(text[i]))
      {
        return false;
      }
    }

    try
    {
      color = (Color)ColorConverter.ConvertFromString(text);
    }
    catch (FormatException)
    {
      return false;
    }

    normalized = color.A == byte.MaxValue
        ? $"#{color.R:X2}{color.G:X2}{color.B:X2}"
        : $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}";
    return true;
  }
}

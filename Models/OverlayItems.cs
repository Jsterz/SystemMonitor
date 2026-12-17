namespace SystemMonitor.Models;

/// <summary>How an overlay item is drawn in the live overlay and the preview mockup.</summary>
public enum OverlayItemPresentation
{
  FpsHero,
  BarRow,
  TextRow,
  TargetRow
}

/// <summary>Static description of one toggleable overlay item.</summary>
public sealed record OverlayItemDefinition(
    string Id,
    string Label,
    string Group,
    OverlayItemPresentation Presentation,
    bool DefaultEnabled,
    string DefaultFontFamily,
    int DefaultFontSize,
    bool DefaultBold = false,
    bool DefaultItalic = false,
    bool DefaultUnderline = false,
    int DefaultBarThickness = 6);

/// <summary>
/// User-editable state for one overlay item. Stored per item in
/// SystemMonitor.json so every item keeps its own font and size.
/// </summary>
public sealed class OverlayItemSettings
{
  public bool Enabled { get; set; }

  public string FontFamily { get; set; } = string.Empty;

  public int FontSize { get; set; }

  public bool Bold { get; set; }

  public bool Italic { get; set; }

  public bool Underline { get; set; }

  public int BarThickness { get; set; }

  public OverlayItemSettings Clone() => new()
  {
    Enabled = Enabled,
    FontFamily = FontFamily,
    FontSize = FontSize,
    Bold = Bold,
    Italic = Italic,
    Underline = Underline,
    BarThickness = BarThickness
  };
}

/// <summary>
/// The full catalogue of overlay items: the five original items (enabled by
/// default) plus gamer-focused additions (all disabled by default).
/// </summary>
public static class OverlayItemCatalog
{
  public const int MinFontSize = 8;
  public const int MaxFontSize = 72;

  public const string DefaultUiFont = "Segoe UI";
  public const string DefaultMonoFont = "Cascadia Mono";

  public static IReadOnlyList<string> FontFamilies { get; } = new[]
  {
    "Segoe UI",
    "Segoe UI Variable Text",
    "Cascadia Mono",
    "Consolas",
    "Arial",
    "Calibri",
    "Courier New",
    "Georgia",
    "Impact",
    "Tahoma",
    "Trebuchet MS",
    "Verdana"
  };

  public static IReadOnlyList<int> FontSizes { get; } =
      Enumerable.Range(MinFontSize, MaxFontSize - MinFontSize + 1).ToArray();

  public static IReadOnlyList<OverlayItemDefinition> Definitions { get; } = new[]
  {
    // Original overlay items — enabled by default.
    new OverlayItemDefinition(
        "fps", "FPS", "Core", OverlayItemPresentation.FpsHero, true,
        DefaultMonoFont, 42, DefaultBold: true),
    new OverlayItemDefinition(
        "cpu", "CPU", "Core", OverlayItemPresentation.BarRow, true,
        DefaultUiFont, 11),
    new OverlayItemDefinition(
        "gpu", "GPU", "Core", OverlayItemPresentation.BarRow, true,
        DefaultUiFont, 11),
    new OverlayItemDefinition(
        "ram", "RAM", "Core", OverlayItemPresentation.BarRow, true,
        DefaultUiFont, 11),
    new OverlayItemDefinition(
        "target", "Target application", "Core", OverlayItemPresentation.TargetRow, true,
        DefaultUiFont, 11),

    // Gamer-focused additions — disabled by default.
    new OverlayItemDefinition(
        "cpu.temp", "CPU temperature", "CPU", OverlayItemPresentation.TextRow, false,
        DefaultMonoFont, 11),
    new OverlayItemDefinition(
        "cpu.clock", "CPU clock speed", "CPU", OverlayItemPresentation.TextRow, false,
        DefaultMonoFont, 11),
    new OverlayItemDefinition(
        "fan", "Fan speed (RPM)", "Cooling", OverlayItemPresentation.TextRow, false,
        DefaultMonoFont, 11),
    new OverlayItemDefinition(
        "gpu.temp", "GPU temperature", "GPU", OverlayItemPresentation.TextRow, false,
        DefaultMonoFont, 11),
    new OverlayItemDefinition(
        "gpu.clock", "GPU clock speed", "GPU", OverlayItemPresentation.TextRow, false,
        DefaultMonoFont, 11),
    new OverlayItemDefinition(
        "gpu.vram", "VRAM (used / total)", "GPU", OverlayItemPresentation.BarRow, false,
        DefaultUiFont, 11),
    new OverlayItemDefinition(
        "gpu.vramtemp", "VRAM temperature", "GPU", OverlayItemPresentation.TextRow, false,
        DefaultMonoFont, 11),
    new OverlayItemDefinition(
        "gpu.fan", "GPU fan speed", "Cooling", OverlayItemPresentation.TextRow, false,
        DefaultMonoFont, 11),
    new OverlayItemDefinition(
        "gpu2.usage", "GPU 2 usage", "Multi-GPU", OverlayItemPresentation.BarRow, false,
        DefaultUiFont, 11),
    new OverlayItemDefinition(
        "gpu2.temp", "GPU 2 temperature", "Multi-GPU", OverlayItemPresentation.TextRow, false,
        DefaultMonoFont, 11),
    new OverlayItemDefinition(
        "gpu2.clock", "GPU 2 clock speed", "Multi-GPU", OverlayItemPresentation.TextRow, false,
        DefaultMonoFont, 11),
    new OverlayItemDefinition(
        "gpu2.vram", "GPU 2 VRAM", "Multi-GPU", OverlayItemPresentation.BarRow, false,
        DefaultUiFont, 11),
    new OverlayItemDefinition(
        "gpu2.fan", "GPU 2 fan speed", "Multi-GPU", OverlayItemPresentation.TextRow, false,
        DefaultMonoFont, 11)
  };

  public static IReadOnlyDictionary<string, OverlayItemDefinition> ById { get; } =
      Definitions.ToDictionary(d => d.Id, StringComparer.Ordinal);

  /// <summary>Normalizes a saved item order into a full, duplicate-free list of catalogue ids.</summary>
  public static List<string> NormalizeOrder(IReadOnlyList<string>? source)
  {
    var result = new List<string>();
    var seen = new HashSet<string>(StringComparer.Ordinal);

    if (source is not null)
    {
      foreach (var id in source)
      {
        if (string.IsNullOrWhiteSpace(id) || !ById.ContainsKey(id) || !seen.Add(id))
        {
          continue;
        }

        result.Add(id);
      }
    }

    foreach (var definition in Definitions)
    {
      if (seen.Add(definition.Id))
      {
        result.Add(definition.Id);
      }
    }

    return result;
  }

  public static IReadOnlyList<OverlayItemDefinition> GetOrderedDefinitions(IReadOnlyList<string>? order) =>
      NormalizeOrder(order).Select(id => ById[id]).ToList();

  public static OverlayItemSettings CreateDefault(OverlayItemDefinition definition) => new()
  {
    Enabled = definition.DefaultEnabled,
    FontFamily = definition.DefaultFontFamily,
    FontSize = definition.DefaultFontSize,
    Bold = definition.DefaultBold,
    Italic = definition.DefaultItalic,
    Underline = definition.DefaultUnderline,
    BarThickness = definition.DefaultBarThickness
  };

  public static Dictionary<string, OverlayItemSettings> CreateDefaults() =>
      Definitions.ToDictionary(
          d => d.Id,
          CreateDefault,
          StringComparer.Ordinal);

  public static string NormalizeFontFamily(string? family, OverlayItemDefinition definition)
  {
    if (!string.IsNullOrWhiteSpace(family))
    {
      var match = FontFamilies.FirstOrDefault(f =>
          string.Equals(f, family, StringComparison.OrdinalIgnoreCase));
      if (match is not null)
      {
        return match;
      }
    }

    return definition.DefaultFontFamily;
  }

  public static int NormalizeFontSize(int size, OverlayItemDefinition definition) =>
      size <= 0 ? definition.DefaultFontSize : Math.Clamp(size, MinFontSize, MaxFontSize);

  public const int MinBarThickness = 2;
  public const int MaxBarThickness = 16;

  public static int NormalizeBarThickness(int thickness, OverlayItemDefinition definition) =>
      thickness <= 0 ? definition.DefaultBarThickness : Math.Clamp(thickness, MinBarThickness, MaxBarThickness);

  /// <summary>
  /// Ensures the dictionary contains an entry for every catalog item, clamps
  /// values and drops unknown keys. Missing entries receive their defaults so
  /// old settings files upgrade cleanly (new items stay off by default).
  /// </summary>
  public static Dictionary<string, OverlayItemSettings> Normalize(
      IReadOnlyDictionary<string, OverlayItemSettings>? source)
  {
    var result = new Dictionary<string, OverlayItemSettings>(StringComparer.Ordinal);

    foreach (var definition in Definitions)
    {
      if (source is not null && source.TryGetValue(definition.Id, out var existing) && existing is not null)
      {
        result[definition.Id] = new OverlayItemSettings
        {
          Enabled = existing.Enabled,
          FontFamily = NormalizeFontFamily(existing.FontFamily, definition),
          FontSize = NormalizeFontSize(existing.FontSize, definition),
          Bold = existing.Bold,
          Italic = existing.Italic,
          Underline = existing.Underline,
          BarThickness = NormalizeBarThickness(existing.BarThickness, definition)
        };
      }
      else
      {
        result[definition.Id] = CreateDefault(definition);
      }
    }

    return result;
  }

  public static OverlayItemSettings Normalize(
      string id,
      OverlayItemSettings? settings)
  {
    if (!ById.TryGetValue(id, out var definition))
    {
      return new OverlayItemSettings();
    }

    var source = settings ?? CreateDefault(definition);
    return new OverlayItemSettings
    {
      Enabled = source.Enabled,
      FontFamily = NormalizeFontFamily(source.FontFamily, definition),
      FontSize = NormalizeFontSize(source.FontSize, definition),
      Bold = source.Bold,
      Italic = source.Italic,
      Underline = source.Underline,
      BarThickness = NormalizeBarThickness(source.BarThickness, definition)
    };
  }

  public static bool StylesEqual(
      IReadOnlyDictionary<string, OverlayItemSettings>? left,
      IReadOnlyDictionary<string, OverlayItemSettings>? right)
  {
    if (ReferenceEquals(left, right))
    {
      return true;
    }

    if (left is null || right is null)
    {
      return false;
    }

    foreach (var definition in Definitions)
    {
      left.TryGetValue(definition.Id, out var a);
      right.TryGetValue(definition.Id, out var b);

      var aEnabled = a?.Enabled ?? definition.DefaultEnabled;
      var bEnabled = b?.Enabled ?? definition.DefaultEnabled;

      if (aEnabled != bEnabled)
      {
        return false;
      }

      if (!aEnabled)
      {
        continue;
      }

      var aFamily = a?.FontFamily ?? definition.DefaultFontFamily;
      var bFamily = b?.FontFamily ?? definition.DefaultFontFamily;
      var aSize = a?.FontSize > 0 ? a.FontSize : definition.DefaultFontSize;
      var bSize = b?.FontSize > 0 ? b.FontSize : definition.DefaultFontSize;

      if (!string.Equals(aFamily, bFamily, StringComparison.Ordinal) ||
          aSize != bSize ||
          (a?.Bold ?? definition.DefaultBold) != (b?.Bold ?? definition.DefaultBold) ||
          (a?.Italic ?? definition.DefaultItalic) != (b?.Italic ?? definition.DefaultItalic) ||
          (a?.Underline ?? definition.DefaultUnderline) != (b?.Underline ?? definition.DefaultUnderline) ||
          (a?.BarThickness > 0 ? a.BarThickness : definition.DefaultBarThickness) !=
          (b?.BarThickness > 0 ? b.BarThickness : definition.DefaultBarThickness))
      {
        return false;
      }
    }

    return true;
  }
}

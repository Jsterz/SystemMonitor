namespace SystemMonitor.Models;

/// <summary>How an overlay item is drawn in the live overlay and the preview mockup.</summary>
public enum OverlayItemPresentation
{
  FpsHero,
  BarRow,
  TextRow,
  TargetRow
}

/// <summary>One customisable visual part of an overlay item.</summary>
public enum OverlayElementRole
{
  Heading,
  Label,
  Value,
  Chart,
  Bar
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
/// Editable style for one visual element (heading, label, value, chart or
/// bar) of an overlay item. An empty <see cref="Color"/> inherits the global
/// palette colour for that element so existing colour settings keep working.
/// </summary>
public sealed class OverlayElementSettings
{
  public string FontFamily { get; set; } = string.Empty;

  public int FontSize { get; set; }

  public bool Bold { get; set; }

  public bool Italic { get; set; }

  public bool Underline { get; set; }

  /// <summary>Hex colour override; empty inherits the palette colour.</summary>
  public string Color { get; set; } = string.Empty;

  /// <summary>
  /// Background/track hex colour override for chart and bar elements;
  /// empty inherits the palette background (bar/graph track).
  /// </summary>
  public string BackgroundColor { get; set; } = string.Empty;

  /// <summary>
  /// Opacity of the front colour / text, in percent (0 = invisible,
  /// 100 = solid).
  /// </summary>
  public int OpacityPercent { get; set; } = 100;

  /// <summary>
  /// Opacity of the back colour (chart panel or bar track), in percent.
  /// A negative value is a legacy file without a separate back opacity and
  /// inherits <see cref="OpacityPercent"/> during normalization.
  /// </summary>
  public int BackgroundOpacityPercent { get; set; } = -1;

  /// <summary>
  /// Size for non-text elements: chart height or bar thickness in pixels.
  /// Unused (0) for text elements.
  /// </summary>
  public int Size { get; set; }

  public OverlayElementSettings Clone() => new()
  {
    FontFamily = FontFamily,
    FontSize = FontSize,
    Bold = Bold,
    Italic = Italic,
    Underline = Underline,
    Color = Color,
    BackgroundColor = BackgroundColor,
    OpacityPercent = OpacityPercent,
    BackgroundOpacityPercent = BackgroundOpacityPercent,
    Size = Size
  };
}

/// <summary>
/// User-editable state for one overlay item. Stored per item in
/// SystemMonitor.json so every item keeps its own base font/size plus
/// per-element styles for its heading, labels, values, chart and bar.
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

  /// <summary>Per-element styles keyed by <see cref="OverlayElementRole"/> name.</summary>
  public Dictionary<string, OverlayElementSettings> Elements { get; set; } = new(StringComparer.OrdinalIgnoreCase);

  public OverlayElementSettings? GetElement(OverlayElementRole role)
  {
    if (Elements is null)
    {
      return null;
    }

    foreach (var pair in Elements)
    {
      if (string.Equals(pair.Key, role.ToString(), StringComparison.OrdinalIgnoreCase))
      {
        return pair.Value;
      }
    }

    return null;
  }

  public OverlayItemSettings Clone() => new()
  {
    Enabled = Enabled,
    FontFamily = FontFamily,
    FontSize = FontSize,
    Bold = Bold,
    Italic = Italic,
    Underline = Underline,
    BarThickness = BarThickness,
    Elements = Elements is null
        ? new Dictionary<string, OverlayElementSettings>(StringComparer.OrdinalIgnoreCase)
        : Elements.ToDictionary(
            pair => pair.Key,
            pair => pair.Value?.Clone() ?? new OverlayElementSettings(),
            StringComparer.OrdinalIgnoreCase)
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

  public const int MinBarThickness = 2;
  public const int MaxBarThickness = 16;

  public const int DefaultChartHeight = 38;
  public const int MinChartHeight = 16;
  public const int MaxChartHeight = 120;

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
        "fps.frametime", "Frame time", "Core", OverlayItemPresentation.TextRow, false,
        DefaultMonoFont, 11),
    new OverlayItemDefinition(
        "fps.low01", "0.1% low FPS", "Core", OverlayItemPresentation.TextRow, false,
        DefaultMonoFont, 11),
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
        "gpu.power", "GPU power", "GPU", OverlayItemPresentation.TextRow, false,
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
        "gpu2.vram", "VRAM 2", "Multi-GPU", OverlayItemPresentation.BarRow, false,
        DefaultUiFont, 11),
    new OverlayItemDefinition(
        "gpu2.fan", "GPU 2 fan speed", "Multi-GPU", OverlayItemPresentation.TextRow, false,
        DefaultMonoFont, 11)
  };

  public static IReadOnlyDictionary<string, OverlayItemDefinition> ById { get; } =
      Definitions.ToDictionary(d => d.Id, StringComparer.Ordinal);

  /// <summary>The element roles rendered by an overlay item presentation.</summary>
  public static IReadOnlyList<OverlayElementRole> RolesFor(OverlayItemPresentation presentation) => presentation switch
  {
    OverlayItemPresentation.FpsHero => new[]
    {
      OverlayElementRole.Heading,
      OverlayElementRole.Label,
      OverlayElementRole.Value,
      OverlayElementRole.Chart
    },
    OverlayItemPresentation.BarRow => new[]
    {
      OverlayElementRole.Heading,
      OverlayElementRole.Label,
      OverlayElementRole.Bar,
      OverlayElementRole.Value
    },
    _ => new[] { OverlayElementRole.Heading, OverlayElementRole.Value }
  };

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

  public static OverlayItemSettings CreateDefault(OverlayItemDefinition definition)
  {
    var settings = new OverlayItemSettings
    {
      Enabled = definition.DefaultEnabled,
      FontFamily = definition.DefaultFontFamily,
      FontSize = definition.DefaultFontSize,
      Bold = definition.DefaultBold,
      Italic = definition.DefaultItalic,
      Underline = definition.DefaultUnderline,
      BarThickness = definition.DefaultBarThickness,
      Elements = new Dictionary<string, OverlayElementSettings>(StringComparer.OrdinalIgnoreCase)
    };

    foreach (var role in RolesFor(definition.Presentation))
    {
      settings.Elements[role.ToString()] = CreateDefaultElement(
          definition,
          role,
          definition.DefaultFontFamily,
          definition.DefaultFontSize,
          definition.DefaultBold,
          definition.DefaultItalic,
          definition.DefaultUnderline,
          definition.DefaultBarThickness);
    }

    return settings;
  }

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
          string.Equals(f, family.Trim(), StringComparison.OrdinalIgnoreCase));
      if (match is not null)
      {
        return match;
      }
    }

    return definition.DefaultFontFamily;
  }

  public static int NormalizeFontSize(int size, OverlayItemDefinition definition) =>
      size <= 0 ? definition.DefaultFontSize : Math.Clamp(size, MinFontSize, MaxFontSize);

  public static int NormalizeBarThickness(int thickness, OverlayItemDefinition definition) =>
      thickness <= 0 ? definition.DefaultBarThickness : Math.Clamp(thickness, MinBarThickness, MaxBarThickness);

  private static int DefaultElementFontSize(
      OverlayItemDefinition definition,
      OverlayElementRole role,
      int baseSize)
  {
    var size = role switch
    {
      OverlayElementRole.Label when definition.Presentation == OverlayItemPresentation.FpsHero =>
          (int)Math.Round(baseSize * 0.24),
      OverlayElementRole.Label when definition.Presentation == OverlayItemPresentation.BarRow =>
          (int)Math.Round(baseSize * 0.72),
      OverlayElementRole.Value when definition.Presentation == OverlayItemPresentation.FpsHero =>
          (int)Math.Round(baseSize * 0.33),
      _ => baseSize
    };

    return Math.Clamp(size, MinFontSize, MaxFontSize);
  }

  public static int NormalizeElementSize(
      int size,
      OverlayItemDefinition definition,
      OverlayElementRole role) => role switch
  {
    OverlayElementRole.Chart => size <= 0 ? DefaultChartHeight : Math.Clamp(size, MinChartHeight, MaxChartHeight),
    OverlayElementRole.Bar => size <= 0
        ? definition.DefaultBarThickness
        : Math.Clamp(size, MinBarThickness, MaxBarThickness),
    _ => 0
  };

  public static OverlayElementSettings CreateDefaultElement(
      OverlayItemDefinition definition,
      OverlayElementRole role,
      string? baseFontFamily = null,
      int baseFontSize = 0,
      bool? baseBold = null,
      bool? baseItalic = null,
      bool? baseUnderline = null,
      int baseBarThickness = 0)
  {
    var family = NormalizeFontFamily(baseFontFamily, definition);
    var size = baseFontSize > 0 ? baseFontSize : definition.DefaultFontSize;
    var thickness = baseBarThickness > 0
        ? Math.Clamp(baseBarThickness, MinBarThickness, MaxBarThickness)
        : definition.DefaultBarThickness;

    return new OverlayElementSettings
    {
      FontFamily = family,
      FontSize = DefaultElementFontSize(definition, role, size),
      Bold = baseBold ?? definition.DefaultBold,
      Italic = baseItalic ?? definition.DefaultItalic,
      Underline = baseUnderline ?? definition.DefaultUnderline,
      Color = string.Empty,
      BackgroundColor = string.Empty,
      OpacityPercent = 100,
      BackgroundOpacityPercent = 100,
      Size = role switch
      {
        OverlayElementRole.Chart => DefaultChartHeight,
        OverlayElementRole.Bar => thickness,
        _ => 0
      }
    };
  }

  private static OverlayElementSettings NormalizeElement(
      OverlayItemDefinition definition,
      OverlayElementRole role,
      OverlayElementSettings? existing,
      OverlayItemSettings baseSettings)
  {
    var fallback = CreateDefaultElement(
        definition,
        role,
        baseSettings.FontFamily,
        baseSettings.FontSize,
        baseSettings.Bold,
        baseSettings.Italic,
        baseSettings.Underline,
        baseSettings.BarThickness);

    if (existing is null)
    {
      return fallback;
    }

    var family = fallback.FontFamily;
    if (!string.IsNullOrWhiteSpace(existing.FontFamily))
    {
      var match = FontFamilies.FirstOrDefault(f =>
          string.Equals(f, existing.FontFamily.Trim(), StringComparison.OrdinalIgnoreCase));
      if (match is not null)
      {
        family = match;
      }
    }

    var color = !string.IsNullOrWhiteSpace(existing.Color) &&
                OverlayColors.TryNormalizeHex(existing.Color, out var normalizedColor)
        ? normalizedColor
        : string.Empty;

    var supportsBackground = role is OverlayElementRole.Chart or OverlayElementRole.Bar;
    var backgroundColor = supportsBackground &&
                          !string.IsNullOrWhiteSpace(existing.BackgroundColor) &&
                          OverlayColors.TryNormalizeHex(existing.BackgroundColor, out var normalizedBackground)
        ? normalizedBackground
        : string.Empty;

    var opacity = Math.Clamp(existing.OpacityPercent, 0, 100);
    var backgroundOpacity = existing.BackgroundOpacityPercent < 0
        ? opacity
        : Math.Clamp(existing.BackgroundOpacityPercent, 0, 100);

    return new OverlayElementSettings
    {
      FontFamily = family,
      FontSize = existing.FontSize > 0
          ? Math.Clamp(existing.FontSize, MinFontSize, MaxFontSize)
          : fallback.FontSize,
      Bold = existing.Bold,
      Italic = existing.Italic,
      Underline = existing.Underline,
      Color = color,
      BackgroundColor = backgroundColor,
      OpacityPercent = opacity,
      BackgroundOpacityPercent = backgroundOpacity,
      Size = NormalizeElementSize(existing.Size, definition, role)
    };
  }

  private static OverlayItemSettings Normalize(
      OverlayItemDefinition definition,
      OverlayItemSettings? settings)
  {
    var source = settings ?? CreateDefault(definition);

    var normalized = new OverlayItemSettings
    {
      Enabled = source.Enabled,
      FontFamily = NormalizeFontFamily(source.FontFamily, definition),
      FontSize = NormalizeFontSize(source.FontSize, definition),
      Bold = source.Bold,
      Italic = source.Italic,
      Underline = source.Underline,
      BarThickness = NormalizeBarThickness(source.BarThickness, definition),
      Elements = new Dictionary<string, OverlayElementSettings>(StringComparer.OrdinalIgnoreCase)
    };

    foreach (var role in RolesFor(definition.Presentation))
    {
      normalized.Elements[role.ToString()] = NormalizeElement(
          definition,
          role,
          source.GetElement(role),
          normalized);
    }

    return normalized;
  }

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
      OverlayItemSettings? existing = null;
      source?.TryGetValue(definition.Id, out existing);
      result[definition.Id] = Normalize(definition, existing);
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

    return Normalize(definition, settings);
  }

  private static bool ElementsEqual(OverlayElementSettings? left, OverlayElementSettings? right)
  {
    if (left is null || right is null)
    {
      return ReferenceEquals(left, right);
    }

    return string.Equals(left.FontFamily, right.FontFamily, StringComparison.Ordinal) &&
           left.FontSize == right.FontSize &&
           left.Bold == right.Bold &&
           left.Italic == right.Italic &&
           left.Underline == right.Underline &&
           string.Equals(left.Color, right.Color, StringComparison.Ordinal) &&
           string.Equals(left.BackgroundColor, right.BackgroundColor, StringComparison.Ordinal) &&
           left.OpacityPercent == right.OpacityPercent &&
           left.BackgroundOpacityPercent == right.BackgroundOpacityPercent &&
           left.Size == right.Size;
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
      left.TryGetValue(definition.Id, out var rawLeft);
      right.TryGetValue(definition.Id, out var rawRight);

      var a = Normalize(definition, rawLeft);
      var b = Normalize(definition, rawRight);

      if (a.Enabled != b.Enabled)
      {
        return false;
      }

      if (!a.Enabled)
      {
        continue;
      }

      if (!string.Equals(a.FontFamily, b.FontFamily, StringComparison.Ordinal) ||
          a.FontSize != b.FontSize ||
          a.Bold != b.Bold ||
          a.Italic != b.Italic ||
          a.Underline != b.Underline ||
          a.BarThickness != b.BarThickness)
      {
        return false;
      }

      foreach (var role in RolesFor(definition.Presentation))
      {
        if (!ElementsEqual(a.GetElement(role), b.GetElement(role)))
        {
          return false;
        }
      }
    }

    return true;
  }
}

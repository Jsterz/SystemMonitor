namespace SystemMonitor.Models;

/// <summary>
/// Capability and row-label semantics for overlay items. Kept separate from
/// the catalog so rendering and settings can share the same rules without
/// depending on sensor code.
/// </summary>
public static class OverlayItemSupport
{
  private static readonly HashSet<string> AlwaysAvailableIds = new(StringComparer.Ordinal)
  {
    "fps",
    "fps.frametime",
    "fps.low01",
    "cpu",
    "ram",
    "target"
  };

  private static readonly HashSet<string> GpuPrimaryIds = new(StringComparer.Ordinal)
  {
    "gpu",
    "gpu.temp",
    "gpu.clock",
    "gpu.vram",
    "gpu.vramtemp",
    "gpu.fan",
    "gpu.power"
  };

  private static readonly HashSet<string> GpuSecondaryIds = new(StringComparer.Ordinal)
  {
    "gpu2.usage",
    "gpu2.temp",
    "gpu2.clock",
    "gpu2.vram",
    "gpu2.fan"
  };

  /// <summary>All 21 catalog item ids, compared ordinally.</summary>
  public static IReadOnlySet<string> AllItemIds { get; } = new HashSet<string>(StringComparer.Ordinal)
  {
    "fps",
    "fps.frametime",
    "fps.low01",
    "cpu",
    "gpu",
    "ram",
    "target",
    "cpu.temp",
    "cpu.clock",
    "fan",
    "gpu.temp",
    "gpu.clock",
    "gpu.vram",
    "gpu.vramtemp",
    "gpu.fan",
    "gpu.power",
    "gpu2.usage",
    "gpu2.temp",
    "gpu2.clock",
    "gpu2.vram",
    "gpu2.fan"
  };

  /// <summary>
  /// True when the item can be shown: unknown capabilities (null) mean all
  /// items are supported, core items are always available, and optional items
  /// require the capability set to contain their id.
  /// </summary>
  public static bool IsSupported(string id, IReadOnlySet<string>? availableItemIds)
  {
    if (availableItemIds is null)
    {
      return true;
    }

    if (AlwaysAvailableIds.Contains(id))
    {
      return true;
    }

    return availableItemIds.Contains(id);
  }

  public static bool IsGpuPrimary(string id) => GpuPrimaryIds.Contains(id);

  public static bool IsGpuSecondary(string id) => GpuSecondaryIds.Contains(id);

  /// <summary>
  /// GPU rows are numbered only when both a primary and a secondary GPU item
  /// are enabled and supported. Null, empty and unknown ids are ignored.
  /// </summary>
  public static bool ShouldNumberGpuRows(IEnumerable<string> enabledSupportedIds)
  {
    if (enabledSupportedIds is null)
    {
      return false;
    }

    var hasPrimary = false;
    var hasSecondary = false;

    foreach (var id in enabledSupportedIds)
    {
      if (string.IsNullOrEmpty(id))
      {
        continue;
      }

      if (IsGpuPrimary(id))
      {
        hasPrimary = true;
      }
      else if (IsGpuSecondary(id))
      {
        hasSecondary = true;
      }

      if (hasPrimary && hasSecondary)
      {
        return true;
      }
    }

    return false;
  }

  /// <summary>Unnumbered overlay row label for an item id.</summary>
  public static string BaseRowLabel(string id) => id switch
  {
    "fps" => "FPS",
    "fps.frametime" => "FRAME TIME",
    "fps.low01" => "0.1% LOW",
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
    "gpu.power" => "GPU POWER",
    "gpu2.usage" => "GPU",
    "gpu2.temp" => "GPU TEMP",
    "gpu2.clock" => "GPU CLOCK",
    "gpu2.vram" => "VRAM",
    "gpu2.fan" => "GPU FAN",
    _ => id
  };

  /// <summary>
  /// Numbered overlay row label for GPU items; non-GPU ids keep their base
  /// label.
  /// </summary>
  public static string NumberedRowLabel(string id) => id switch
  {
    "gpu" => "GPU 1",
    "gpu.temp" => "GPU 1 TEMP",
    "gpu.clock" => "GPU 1 CLOCK",
    "gpu.vram" => "VRAM 1",
    "gpu.vramtemp" => "VRAM 1 TEMP",
    "gpu.fan" => "GPU 1 FAN",
    "gpu.power" => "GPU 1 POWER",
    "gpu2.usage" => "GPU 2",
    "gpu2.temp" => "GPU 2 TEMP",
    "gpu2.clock" => "GPU 2 CLOCK",
    "gpu2.vram" => "VRAM 2",
    "gpu2.fan" => "GPU 2 FAN",
    _ => BaseRowLabel(id)
  };
}

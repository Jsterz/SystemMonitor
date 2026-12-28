namespace SystemMonitor;

/// <summary>
/// Pure maths for choosing the first-show window height. Split from the window
/// so the fit-to-work-area decision can be unit tested without creating a
/// window.
/// </summary>
internal static class InitialWindowSizing
{
  /// <summary>
  /// The window height for the first show. When the full content fits in the
  /// work area (or the work area is unknown) the full height is used;
  /// otherwise the height is reduced to the first card so the window stays on
  /// screen. The result is never below <paramref name="minHeight"/>.
  /// Negative content, header and chrome heights are treated as zero.
  /// </summary>
  public static double ComputeHeight(
      double fullContentHeight,
      double firstCardHeight,
      double headerHeight,
      double chromeHeight,
      double workAreaHeight,
      double minHeight)
  {
    var content = Math.Max(0, fullContentHeight);
    var firstCard = Math.Max(0, firstCardHeight);
    var header = Math.Max(0, headerHeight);
    var chrome = Math.Max(0, chromeHeight);

    var fullTotal = chrome + header + content;
    var firstTotal = chrome + header + firstCard;

    if (workAreaHeight <= 0)
    {
      return Math.Max(minHeight, fullTotal);
    }

    if (fullTotal <= workAreaHeight)
    {
      return Math.Max(minHeight, fullTotal);
    }

    return Math.Max(minHeight, Math.Min(firstTotal, workAreaHeight));
  }
}

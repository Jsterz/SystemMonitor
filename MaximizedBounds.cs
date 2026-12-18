using SystemMonitor.Interop;

namespace SystemMonitor;

/// <summary>
/// Encoded <c>MINMAXINFO</c> values plus the per-axis size correction needed
/// when Windows' primary-relative maximize sizing cannot express the exact
/// work-area size directly.
/// </summary>
internal readonly record struct MaximizedBoundsResult(
    int X,
    int Y,
    int MaxWidth,
    int MaxHeight,
    int CorrectionWidth,
    int CorrectionHeight);

/// <summary>
/// Pure maths for keeping a maximized window on one monitor. Split from the
/// window so the multi-monitor geometry (offsets, negative origins, taskbars)
/// can be unit tested without creating a window.
/// </summary>
internal static class MaximizedBounds
{
  /// <summary>
  /// The <c>MINMAXINFO</c> values for maximizing on a monitor. The position
  /// is relative to the target monitor's top-left. The size is encoded for
  /// Windows' primary-monitor-relative maximize sizing: a request at least
  /// as large as the primary monitor is translated by Windows using the
  /// target-minus-primary difference, so the full target monitor is requested
  /// via the primary size and any remaining work-area difference is returned
  /// as a correction to apply to the maximizing window size.
  /// </summary>
  public static MaximizedBoundsResult Compute(
      NativeMethods.RECT monitor,
      NativeMethods.RECT work,
      NativeMethods.RECT primaryMonitor)
  {
    var desiredWidth = Math.Max(1, work.Right - work.Left);
    var desiredHeight = Math.Max(1, work.Bottom - work.Top);
    var targetWidth = Math.Max(1, monitor.Right - monitor.Left);
    var targetHeight = Math.Max(1, monitor.Bottom - monitor.Top);
    var primaryWidth = Math.Max(1, primaryMonitor.Right - primaryMonitor.Left);
    var primaryHeight = Math.Max(1, primaryMonitor.Bottom - primaryMonitor.Top);

    var (maxWidth, maxHeight, correctionWidth, correctionHeight) = Encode(
        desiredWidth, desiredHeight, targetWidth, targetHeight, primaryWidth, primaryHeight);

    return new MaximizedBoundsResult(
        work.Left - monitor.Left,
        work.Top - monitor.Top,
        maxWidth,
        maxHeight,
        correctionWidth,
        correctionHeight);
  }

  /// <summary>
  /// Windows only translates <c>ptMaxSize</c> through the target-minus-primary
  /// monitor difference when BOTH requested dimensions reach at least the
  /// primary monitor's dimensions. In that case the whole request is treated
  /// as primary-relative and the difference is added to both axes, so request
  /// the primary size to make Windows land on the full target monitor and
  /// return any work-area (taskbar) difference as a correction. When either
  /// dimension is smaller than the primary, Windows uses the request as-is,
  /// so request the desired work size directly with no correction.
  /// </summary>
  private static (int MaxWidth, int MaxHeight, int CorrectionWidth, int CorrectionHeight) Encode(
      int desiredWidth,
      int desiredHeight,
      int targetWidth,
      int targetHeight,
      int primaryWidth,
      int primaryHeight)
  {
    if (desiredWidth >= primaryWidth && desiredHeight >= primaryHeight)
    {
      return (
          primaryWidth,
          primaryHeight,
          desiredWidth == targetWidth ? 0 : desiredWidth - targetWidth,
          desiredHeight == targetHeight ? 0 : desiredHeight - targetHeight);
    }

    return (desiredWidth, desiredHeight, 0, 0);
  }

  /// <summary>
  /// Corrected outer window rect so the window's client area exactly covers
  /// the monitor work area. A maximized window's outer rect includes the
  /// invisible resize frame, so comparing it directly with the work area
  /// would be wrong; the client area is what must line up.
  /// </summary>
  public static (int X, int Y, int Width, int Height) Correct(
      NativeMethods.RECT window,
      NativeMethods.RECT client,
      NativeMethods.POINT clientOrigin,
      NativeMethods.RECT work)
  {
    var deltaX = work.Left - clientOrigin.X;
    var deltaY = work.Top - clientOrigin.Y;
    var deltaWidth = (work.Right - work.Left) - (client.Right - client.Left);
    var deltaHeight = (work.Bottom - work.Top) - (client.Bottom - client.Top);

    return (
        window.Left + deltaX,
        window.Top + deltaY,
        Math.Max(1, (window.Right - window.Left) + deltaWidth),
        Math.Max(1, (window.Bottom - window.Top) + deltaHeight));
  }
}

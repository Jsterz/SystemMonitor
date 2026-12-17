using SystemMonitor.Interop;

namespace SystemMonitor;

/// <summary>
/// Pure maths for keeping a maximized window on one monitor. Split from the
/// window so the multi-monitor geometry (offsets, negative origins, taskbars)
/// can be unit tested without creating a window.
/// </summary>
internal static class MaximizedBounds
{
  /// <summary>
  /// The <c>MINMAXINFO</c> values for maximizing on a monitor: the position is
  /// relative to the monitor's top-left, the size is the work area (which
  /// excludes the taskbar and any other app bars).
  /// </summary>
  public static (int X, int Y, int Width, int Height) Compute(
      NativeMethods.RECT monitor,
      NativeMethods.RECT work) =>
      (work.Left - monitor.Left,
       work.Top - monitor.Top,
       Math.Max(1, work.Right - work.Left),
       Math.Max(1, work.Bottom - work.Top));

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

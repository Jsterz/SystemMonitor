using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using SystemMonitor.Interop;
using SystemMonitor.Models;
using SystemMonitor.Services;
using SystemMonitor.ViewModels;
using DrawingRectangle = System.Drawing.Rectangle;

namespace SystemMonitor;

public partial class OverlayWindow : Window
{
  // Design size of the overlay, expressed against a 1920x1080 reference screen.
  private const double ReferenceScreenWidth = 1920;
  private const double ReferenceScreenHeight = 1080;
  private const int DesignMargin = 20;

  private readonly OverlayViewModel _viewModel = new();
  private readonly DispatcherTimer _topmostTimer;
  private readonly DispatcherTimer _interactionTimer;
  private readonly DispatcherTimer _fadeTimer;
  private long _fadeStartedAtTicks;
  private int _fadeDurationMs;
  private double _fadeFromOpacity;
  private double _fadeToOpacity;
  private AppSettings _settings = new();
  private bool _applyingLayout;
  private bool _layoutPending;
  private bool _deferredLayoutScheduled;
  private bool _deferredLayoutForced;
  private int _deferredCorrectionCount;
  private double _lastContentScale = -1;
  private double _lastDesiredWidth = -1;
  private double _lastDesiredHeight = -1;
  private bool _interactive;
  private bool _hoverHidden;
  private bool _dragging;
  private NativeMethods.POINT _dragStartCursor;
  private NativeMethods.RECT _dragStartWindow;
  private DrawingRectangle _dragMonitor;

  public OverlayWindow()
  {
    InitializeComponent();
    DataContext = _viewModel;

    _topmostTimer = new DispatcherTimer(DispatcherPriority.Background)
    {
      Interval = TimeSpan.FromSeconds(3)
    };
    _topmostTimer.Tick += (_, _) => KeepTopmost();

    // The overlay is click-through by default. Poll the keyboard so it can
    // become hit-testable while Ctrl+Shift is held, which is how the custom
    // position is dragged. The same tick polls the cursor to hide the overlay
    // while the mouse hovers it.
    _interactionTimer = new DispatcherTimer(DispatcherPriority.Background)
    {
      Interval = TimeSpan.FromMilliseconds(50)
    };
    _interactionTimer.Tick += (_, _) =>
    {
      UpdateDragAvailability();
      UpdateHoverHide();
    };

    // Steps the overlay's opacity toward its target over the configured
    // fade duration, in whichever direction the hover state requires
    // (a duration of 0 never reaches this timer: it snaps at once).
    _fadeTimer = new DispatcherTimer(DispatcherPriority.Background)
    {
      Interval = TimeSpan.FromMilliseconds(16)
    };
    _fadeTimer.Tick += (_, _) => UpdateFade();

    RootBorder.PreviewMouseLeftButtonDown += RootBorder_MouseLeftButtonDown;
    RootBorder.PreviewMouseMove += RootBorder_MouseMove;
    RootBorder.PreviewMouseLeftButtonUp += RootBorder_MouseLeftButtonUp;
    RootBorder.LostMouseCapture += (_, _) => EndDrag();

    SourceInitialized += (_, _) =>
    {
      ApplyClickThroughStyles();
      ApplyLayout();
    };
    DpiChanged += (_, _) =>
    {
      // DPI values come from the cached catalog; refresh before relayout.
      MonitorEnumerator.InvalidateCache();
      ApplyLayout();
    };
    Loaded += (_, _) =>
    {
      ApplyLayout();
      _topmostTimer.Start();
      UpdateInteractionTimer();
    };
    IsVisibleChanged += (_, _) =>
    {
      if (IsVisible)
      {
        ApplyLayout();
        KeepTopmost();
        _topmostTimer.Start();
        UpdateInteractionTimer();
      }
      else
      {
        _topmostTimer.Stop();
        _interactionTimer.Stop();
        _fadeTimer.Stop();
        SetInteractive(false);
        RestoreOpacity();
      }
    };
  }

  protected override void OnClosed(EventArgs e)
  {
    // The dispatcher timers would otherwise keep the dispatcher busy
    // after the window is gone.
    _fadeTimer.Stop();
    _topmostTimer.Stop();
    _interactionTimer.Stop();
    base.OnClosed(e);
  }

  /// <summary>Raised while the overlay is being dragged with the new (x, y) offset.</summary>
  public event Action<int, int>? CustomPositionPreview;

  /// <summary>Raised once a custom drag finishes so the position can be persisted.</summary>
  public event Action<int, int>? CustomPositionChanged;

  /// <summary>Applies settings with a full layout pass (startup, monitor/position switches, show).</summary>
  public void ApplySettings(AppSettings settings) => ApplySettingsCore(settings, forceLayout: true);

  /// <summary>
  /// Applies a live settings edit (sliders, colours): repaints the palette
  /// and opacity immediately but only re-measures/repositions when a
  /// layout-affecting value (monitor, corner, custom spot, scale) changed.
  /// </summary>
  public void ApplyLiveSettings(AppSettings settings) => ApplySettingsCore(settings, forceLayout: false);

  private void ApplySettingsCore(AppSettings settings, bool forceLayout)
  {
    var itemsChanged = forceLayout ||
        !OverlayItemCatalog.StylesEqual(_settings.OverlayItems, settings.OverlayItems) ||
        !OverlayItemCatalog.NormalizeOrder(_settings.OverlayItemOrder)
            .SequenceEqual(OverlayItemCatalog.NormalizeOrder(settings.OverlayItemOrder));
    var needsLayout = itemsChanged ||
        !string.Equals(_settings.MonitorDeviceName, settings.MonitorDeviceName, StringComparison.OrdinalIgnoreCase) ||
        _settings.OverlayCorner != settings.OverlayCorner ||
        _settings.OverlayCustomX != settings.OverlayCustomX ||
        _settings.OverlayCustomY != settings.OverlayCustomY ||
        _settings.OverlayCustomPositionSet != settings.OverlayCustomPositionSet ||
        _settings.OverlayScalePercent != settings.OverlayScalePercent;
    var needsPalette = forceLayout || !Equals(_settings.Colors, settings.Colors);
    var dataMonitorChanged = !string.Equals(
        _settings.DataMonitorDeviceName,
        settings.DataMonitorDeviceName,
        StringComparison.OrdinalIgnoreCase);

    _settings = settings.Clone();
    RootBorder.BorderThickness = new Thickness(_settings.OverlayBorderThickness);

    if (needsPalette)
    {
      _viewModel.ApplyColors(_settings.Colors);
    }

    if (itemsChanged)
    {
      _viewModel.ApplyItems(_settings.OverlayItems, _settings.OverlayItemOrder);
    }

    if (dataMonitorChanged)
    {
      // Switching the measured display starts a fresh FPS graph; samples
      // from the old target no longer describe the new one.
      _viewModel.ClearFpsHistory();
    }

    // A changed fade duration (or turning hover-hide off) supersedes any
    // in-progress fade on a VISIBLE overlay, which snaps to the new
    // opacity below. A hover-hidden overlay is left under fade control:
    // forcing opacity 0 here would flash it dark between the mouse
    // leaving and the 50 ms poll starting the fade back in.
    if (!_settings.HideOverlayOnHover)
    {
      RestoreOpacity();
    }
    else if (!_hoverHidden)
    {
      _fadeTimer.Stop();
      Opacity = _settings.OverlayOpacity;
    }

    UpdateDragAvailability();
    UpdateInteractionTimer();

    if (needsLayout)
    {
      ApplyLayout();

      if (itemsChanged)
      {
        // The item containers are regenerated by the next dispatcher pass,
        // so this first measure still sees the previous rows. One deferred
        // pass re-measures the settled layout and resizes the window to fit
        // exactly the enabled items.
        ScheduleDeferredLayout(force: true);
      }
    }
  }

  /// <summary>
  /// Queues a single deferred layout pass. Coalesced so a burst of item
  /// edits schedules one re-measure, not one per edit. A forced pass always
  /// re-applies the layout (used after item containers are regenerated);
  /// an unforced pass first checks whether the content's desired size
  /// actually changed, so routine snapshot updates do not reposition or
  /// resize the window needlessly.
  /// </summary>
  private void ScheduleDeferredLayout(bool force)
  {
    _deferredLayoutForced |= force;

    if (_deferredLayoutScheduled)
    {
      return;
    }

    _deferredLayoutScheduled = true;
    Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
    {
      _deferredLayoutScheduled = false;
      var forced = _deferredLayoutForced;
      _deferredLayoutForced = false;

      if (forced || ContentDesiredSizeChanged())
      {
        ApplyLayout();
      }
    }));
  }

  public void UpdateSnapshot(SystemSnapshot snapshot)
  {
    _viewModel.Update(snapshot);

    // Item rows collapse/expand (and their subtitle/value text changes)
    // with the data. Without a relayout the window keeps the size from the
    // last layout pass and clips every row below the old height, e.g.
    // showing only the FPS hero row on a fresh start until settings are
    // edited again. Check after the bindings/layout pass settles.
    if (IsVisible)
    {
      ScheduleDeferredLayout(force: false);
    }
  }

  /// <summary>
  /// Measures the unconstrained content and reports whether its design
  /// size differs from the one the current window geometry was based on.
  /// </summary>
  private bool ContentDesiredSizeChanged()
  {
    if (_lastDesiredWidth < 0 || _lastDesiredHeight < 0)
    {
      return true;
    }

    var desired = MeasureContent();
    return Math.Abs(desired.Width - _lastDesiredWidth) > 0.01 ||
           Math.Abs(desired.Height - _lastDesiredHeight) > 0.01;
  }

  private Size MeasureContent()
  {
    RootBorder.InvalidateMeasure();
    RootBorder.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
    return RootBorder.DesiredSize;
  }

  /// <summary>Current overlay top-left relative to its monitor, in pixels.</summary>
  public bool TryGetCustomPosition(out int x, out int y) =>
      TryGetCustomPosition(_settings.MonitorDeviceName, out x, out y);

  /// <summary>
  /// Current overlay top-left relative to the given monitor, in pixels.
  /// Returns false when the window has no handle yet (never shown) and no
  /// custom position was saved, so callers do not mistake "unknown" for
  /// the display origin (0, 0).
  /// </summary>
  public bool TryGetCustomPosition(string? monitorDeviceName, out int x, out int y)
  {
    var handle = new WindowInteropHelper(this).Handle;

    if (handle == IntPtr.Zero || !NativeMethods.GetWindowRect(handle, out var rect))
    {
      if (!_settings.OverlayCustomPositionSet)
      {
        x = 0;
        y = 0;
        return false;
      }

      x = _settings.OverlayCustomX;
      y = _settings.OverlayCustomY;
      return true;
    }

    var screen = MonitorEnumerator.Resolve(monitorDeviceName);

    // Resolve silently falls back to the primary display when the
    // configured monitor is disconnected; coordinates relative to that
    // wrong screen would be persisted as a bogus custom position, so
    // report "no position" instead (the caller then leaves the custom
    // position unset). An explicitly empty name means the primary by
    // convention, so a resolved primary still counts as a match.
    var matchesConfiguredScreen =
        string.Equals(screen.DeviceName, monitorDeviceName, StringComparison.OrdinalIgnoreCase) ||
        (string.IsNullOrWhiteSpace(monitorDeviceName) && screen.IsPrimary);

    if (!matchesConfiguredScreen)
    {
      x = 0;
      y = 0;
      return false;
    }

    x = Math.Max(0, rect.Left - screen.Bounds.Left);
    y = Math.Max(0, rect.Top - screen.Bounds.Top);
    return true;
  }

  public void ApplyLayout()
  {
    if (_applyingLayout)
    {
      // A relayout was requested re-entrantly — normally the DpiChanged
      // raised (synchronously) by the SetWindowPos below when the window
      // crosses to a monitor with a different DPI. Dropping it outright
      // (the previous behaviour) left WPF's own WM_DPICHANGED resize in
      // charge: it applies its suggested rect, scaling the size just
      // requested by the old/new DPI ratio (e.g. 660 -> 990 device pixels
      // moving 1080p@100% -> 4K@150%), so the final window size no longer
      // matched the layout maths below. Remember the request and re-apply
      // once this pass unwinds, when the window already sits on the target
      // monitor at its new DPI.
      _layoutPending = true;
      return;
    }

    var handle = new WindowInteropHelper(this).Handle;
    if (handle == IntPtr.Zero)
    {
      return;
    }

    _applyingLayout = true;

    try
    {
      var screen = MonitorEnumerator.Resolve(_settings.MonitorDeviceName);
      var bounds = screen.Bounds;

      // Measure the content so the window hugs the enabled rows: width
      // grows to fit the longest item and height follows the item count.
      var desired = MeasureContent();
      _lastDesiredWidth = desired.Width;
      _lastDesiredHeight = desired.Height;

      var (dpiScaleX, dpiScaleY) = GetEffectiveDpiScales(screen, handle);
      var (contentScale, width, height, margin) = ComputeScaledLayout(
          desired.Width,
          desired.Height,
          bounds,
          dpiScaleX,
          dpiScaleY,
          _settings.OverlayScalePercent);

      // Scale at render time, not layout time: a LayoutTransform forces a
      // full measure/arrange of the subtree on every scale change, while a
      // RenderTransform only affects drawing. Reuse the frozen transform
      // when the scale has not changed.
      if (Math.Abs(contentScale - _lastContentScale) > 0.0001)
      {
        var transform = new ScaleTransform(contentScale, contentScale);
        transform.Freeze();
        RootBorder.RenderTransform = transform;
        _lastContentScale = contentScale;
      }

      var (x, y) = ComputePosition(bounds, width, height, margin);

      NativeMethods.SetWindowPos(
          handle,
          NativeMethods.HWND_TOPMOST,
          x,
          y,
          width,
          height,
          NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOOWNERZORDER);

      // WPF processes the WM_DPICHANGED raised by the move/resize above
      // inside that SetWindowPos call and may resize the window to its
      // suggested rect afterwards. If the actual rect no longer matches
      // what we asked for, schedule one corrective pass (see finally).
      if (NativeMethods.GetWindowRect(handle, out var rect))
      {
        if (rect.Left != x || rect.Top != y ||
            rect.Right - rect.Left != width || rect.Bottom - rect.Top != height)
        {
          _layoutPending = true;
        }
        else
        {
          _deferredCorrectionCount = 0;
        }
      }
    }
    finally
    {
      _applyingLayout = false;

      if (_layoutPending)
      {
        _layoutPending = false;

        // Bounded so a window manager that keeps fighting the requested
        // size cannot spin the dispatcher forever; a genuine DPI settle
        // converges on the first corrective pass (same-monitor resize
        // raises no further DPI change).
        if (_deferredCorrectionCount < 2)
        {
          _deferredCorrectionCount++;
          Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(ApplyLayout));
        }
        else
        {
          _deferredCorrectionCount = 0;
        }
      }
    }
  }

  /// <summary>
  /// DPI scales to lay out against. While the window still sits on another
  /// monitor these are the target screen's (catalogued) scales, which is
  /// what the upcoming move needs. Once the window's centre is already on
  /// the target monitor, the window's actual DPI is authoritative — that
  /// makes the corrective pass after a cross-DPI move exact even if the
  /// cached catalogue value was stale.
  /// </summary>
  private (double ScaleX, double ScaleY) GetEffectiveDpiScales(ScreenInfo screen, IntPtr handle)
  {
    if (NativeMethods.GetWindowRect(handle, out var rect))
    {
      var centreX = rect.Left + ((rect.Right - rect.Left) / 2);
      var centreY = rect.Top + ((rect.Bottom - rect.Top) / 2);

      if (screen.Bounds.Contains(centreX, centreY))
      {
        var dpi = VisualTreeHelper.GetDpi(this);
        if (dpi.DpiScaleX > 0 && dpi.DpiScaleY > 0)
        {
          return (dpi.DpiScaleX, dpi.DpiScaleY);
        }
      }
    }

    return (screen.ScaleX, screen.ScaleY);
  }

  /// <summary>
  /// Pure layout maths: resolution-relative scaling plus the DPI book-keeping.
  ///
  /// The overlay keeps the same relative size on any display (2x the 1080p
  /// design size on a 4K screen): the short side is compared against 1080
  /// and the long side against 1920, so a portrait screen (1080x1920) sizes
  /// the same as its landscape equivalent, and the user's scale multiplier
  /// applies on top. WPF lays out in DIPs and multiplies by the monitor DPI
  /// scale when drawing, so the RenderTransform scale divides the DPI back
  /// out — leaving the *physical* size (desired × contentScale × DPI) tied
  /// to the resolution alone, identical at 100%, 125%, 150% or 200% scaling.
  /// </summary>
  internal static (double ContentScale, int Width, int Height, int Margin) ComputeScaledLayout(
      double desiredWidth,
      double desiredHeight,
      DrawingRectangle bounds,
      double dpiScaleX,
      double dpiScaleY,
      int scalePercent)
  {
    var shortSide = Math.Min(bounds.Width, bounds.Height);
    var longSide = Math.Max(bounds.Width, bounds.Height);
    var scale = Math.Min(
        shortSide / ReferenceScreenHeight,
        longSide / ReferenceScreenWidth)
        * Math.Clamp(scalePercent, 25, 300) / 100.0;

    var effectiveDpiX = dpiScaleX > 0 ? dpiScaleX : 1.0;
    var effectiveDpiY = dpiScaleY > 0 ? dpiScaleY : 1.0;

    // Non-square DPI (rare, but Windows permits it) deliberately uses the
    // max of the two axes: the single contentScale must fill the window
    // slot consistently on both axes, so the window is sized against the
    // same max-derived dpiScale the uniform RenderTransform uses.
    var dpiScale = Math.Max(effectiveDpiX, effectiveDpiY);
    var contentScale = scale / dpiScale;

    var width = (int)Math.Round(desiredWidth * contentScale * dpiScale);
    var height = (int)Math.Round(desiredHeight * contentScale * dpiScale);
    var margin = (int)Math.Round(DesignMargin * scale);

    return (contentScale, width, height, margin);
  }

  private (int X, int Y) ComputePosition(
      DrawingRectangle bounds,
      int width,
      int height,
      int margin) =>
      ComputePosition(
          bounds,
          width,
          height,
          margin,
          _settings.OverlayCorner,
          _settings.OverlayCustomX,
          _settings.OverlayCustomY);

  internal static (int X, int Y) ComputePosition(
      DrawingRectangle bounds,
      int width,
      int height,
      int margin,
      OverlayCorner corner,
      int customX,
      int customY)
  {
    int x;
    int y;

    if (corner == OverlayCorner.Custom)
    {
      x = bounds.Left + Math.Max(0, customX);
      y = bounds.Top + Math.Max(0, customY);
    }
    else
    {
      var alignRight = corner is
          OverlayCorner.TopRight or OverlayCorner.MiddleRight or OverlayCorner.BottomRight;
      var alignCenterX = corner is
          OverlayCorner.TopCenter or OverlayCorner.Center or OverlayCorner.BottomCenter;
      var alignBottom = corner is
          OverlayCorner.BottomLeft or OverlayCorner.BottomCenter or OverlayCorner.BottomRight;
      var alignMiddleY = corner is
          OverlayCorner.MiddleLeft or OverlayCorner.Center or OverlayCorner.MiddleRight;

      x = alignRight
          ? bounds.Right - width - margin
          : alignCenterX
              ? bounds.Left + ((bounds.Width - width) / 2)
              : bounds.Left + margin;

      y = alignBottom
          ? bounds.Bottom - height - margin
          : alignMiddleY
              ? bounds.Top + ((bounds.Height - height) / 2)
              : bounds.Top + margin;
    }

    x = Math.Clamp(x, bounds.Left, Math.Max(bounds.Left, bounds.Right - width));
    y = Math.Clamp(y, bounds.Top, Math.Max(bounds.Top, bounds.Bottom - height));

    return (x, y);
  }

  private static bool CtrlShiftHeld =>
      (NativeMethods.GetAsyncKeyState(0x11) & 0x8000) != 0
      && (NativeMethods.GetAsyncKeyState(0x10) & 0x8000) != 0;

  /// <summary>
  /// Runs the 50 ms hover/drag poll only when it can do something: hover
  /// hiding is on, or the overlay is in the draggable Custom position.
  /// When neither applies, polling wakes the UI thread 20 times a second
  /// for no reason while a game is running.
  /// </summary>
  private void UpdateInteractionTimer()
  {
    if (!IsVisible)
    {
      return;
    }

    if (_settings.HideOverlayOnHover || _settings.OverlayCorner == OverlayCorner.Custom)
    {
      _interactionTimer.Start();
    }
    else
    {
      _interactionTimer.Stop();
    }
  }

  private void UpdateDragAvailability()
  {
    if (_dragging)
    {
      return;
    }

    var shouldBeInteractive = _settings.OverlayCorner == OverlayCorner.Custom && CtrlShiftHeld;
    SetInteractive(shouldBeInteractive);
  }

  /// <summary>
  /// Fades the overlay away while the cursor is over it so the content
  /// behind it stays visible, then fades it back in once the cursor leaves.
  /// Each direction takes its configured time (0 = instant in that
  /// direction), and changing direction mid-fade reverses from the current
  /// opacity. The window is click-through, so clicks already reach whatever
  /// is underneath; only the opacity has to change. Controlled by the "Hide
  /// overlay when mouse hover over" setting.
  /// </summary>
  private void UpdateHoverHide()
  {
    // Never hide while the overlay can be grabbed for a drag: the cursor
    // would have nothing visible to press on.
    if (!_settings.HideOverlayOnHover || _interactive || _dragging)
    {
      RestoreOpacity();
      return;
    }

    var handle = new WindowInteropHelper(this).Handle;
    if (handle == IntPtr.Zero ||
        !NativeMethods.GetCursorPos(out var cursor) ||
        !NativeMethods.GetWindowRect(handle, out var rect))
    {
      return;
    }

    var hovered = cursor.X >= rect.Left && cursor.X < rect.Right
               && cursor.Y >= rect.Top && cursor.Y < rect.Bottom;

    if (hovered)
    {
      if (_hoverHidden)
      {
        // Already hidden, or fading away (driven by _fadeTimer).
        return;
      }

      // Visible, or fading back in: fade away from the current opacity,
      // reversing a fade-in in progress.
      StartFadeAway();
      return;
    }

    if (!_hoverHidden)
    {
      // Fully visible, or already fading back in (driven by _fadeTimer).
      return;
    }

    // The mouse has left: fade back in from the current opacity (0 when
    // fully hidden), reversing a fade-away in progress.
    StartFadeIn();
  }

  private void StartFadeAway()
  {
    var durationMs = Math.Max(0, _settings.HideOverlayFadeAwayMs);
    _hoverHidden = true;

    if (durationMs == 0)
    {
      _fadeTimer.Stop();
      Opacity = 0;
      return;
    }

    StartFade(Opacity, 0, durationMs);
  }

  private void StartFadeIn()
  {
    var durationMs = Math.Max(0, _settings.HideOverlayReappearDelayMs);

    if (durationMs == 0)
    {
      RestoreOpacity();
      return;
    }

    _hoverHidden = false;
    var targetOpacity = Math.Clamp(_settings.OverlayOpacity, 0.0, 1.0);
    StartFade(Opacity, targetOpacity, durationMs);
  }

  private void StartFade(double fromOpacity, double toOpacity, int durationMs)
  {
    _fadeFromOpacity = fromOpacity;
    _fadeToOpacity = toOpacity;
    _fadeDurationMs = durationMs;
    _fadeStartedAtTicks = Environment.TickCount64;

    _fadeTimer.Stop();
    _fadeTimer.Start();
  }

  private void UpdateFade()
  {
    var elapsedMs = Environment.TickCount64 - _fadeStartedAtTicks;
    var progress = _fadeDurationMs <= 0
        ? 1.0
        : Math.Clamp(elapsedMs / (double)_fadeDurationMs, 0.0, 1.0);

    Opacity = _fadeFromOpacity + ((_fadeToOpacity - _fadeFromOpacity) * progress);

    if (progress >= 1.0)
    {
      _fadeTimer.Stop();
      Opacity = _fadeToOpacity;
    }
  }

  private void RestoreOpacity()
  {
    _fadeTimer.Stop();
    _hoverHidden = false;
    Opacity = Math.Clamp(_settings.OverlayOpacity, 0.0, 1.0);
  }

  private void SetInteractive(bool interactive)
  {
    if (_interactive == interactive)
    {
      return;
    }

    _interactive = interactive;
    SetClickThrough(!interactive);
    RootBorder.Cursor = interactive ? Cursors.SizeAll : null;
  }

  private void RootBorder_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
  {
    if (e.ChangedButton != MouseButton.Left ||
        _settings.OverlayCorner != OverlayCorner.Custom ||
        !CtrlShiftHeld)
    {
      return;
    }

    var handle = new WindowInteropHelper(this).Handle;
    if (handle == IntPtr.Zero ||
        !NativeMethods.GetCursorPos(out _dragStartCursor) ||
        !NativeMethods.GetWindowRect(handle, out _dragStartWindow))
    {
      return;
    }

    _dragMonitor = MonitorEnumerator.Resolve(_settings.MonitorDeviceName).Bounds;
    _dragging = true;
    SetInteractive(true);
    RootBorder.CaptureMouse();
    e.Handled = true;
  }

  private void RootBorder_MouseMove(object sender, MouseEventArgs e)
  {
    if (!_dragging)
    {
      return;
    }

    var handle = new WindowInteropHelper(this).Handle;
    if (handle == IntPtr.Zero || !NativeMethods.GetCursorPos(out var cursor))
    {
      return;
    }

    var width = _dragStartWindow.Right - _dragStartWindow.Left;
    var height = _dragStartWindow.Bottom - _dragStartWindow.Top;

    var x = Math.Clamp(
        _dragStartWindow.Left + (cursor.X - _dragStartCursor.X),
        _dragMonitor.Left,
        Math.Max(_dragMonitor.Left, _dragMonitor.Right - width));
    var y = Math.Clamp(
        _dragStartWindow.Top + (cursor.Y - _dragStartCursor.Y),
        _dragMonitor.Top,
        Math.Max(_dragMonitor.Top, _dragMonitor.Bottom - height));

    NativeMethods.SetWindowPos(
        handle,
        NativeMethods.HWND_TOPMOST,
        x,
        y,
        0,
        0,
        NativeMethods.SWP_NOSIZE
        | NativeMethods.SWP_NOACTIVATE
        | NativeMethods.SWP_NOOWNERZORDER);

    CustomPositionPreview?.Invoke(
        Math.Max(0, x - _dragMonitor.Left),
        Math.Max(0, y - _dragMonitor.Top));

    e.Handled = true;
  }

  private void RootBorder_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
  {
    if (!_dragging)
    {
      return;
    }

    EndDrag();
    e.Handled = true;
  }

  private void EndDrag()
  {
    if (!_dragging)
    {
      return;
    }

    _dragging = false;

    if (RootBorder.IsMouseCaptured)
    {
      RootBorder.ReleaseMouseCapture();
    }

    var handle = new WindowInteropHelper(this).Handle;
    if (handle != IntPtr.Zero && NativeMethods.GetWindowRect(handle, out var rect))
    {
      var monitor = MonitorEnumerator.Resolve(_settings.MonitorDeviceName).Bounds;
      CustomPositionChanged?.Invoke(
          Math.Max(0, rect.Left - monitor.Left),
          Math.Max(0, rect.Top - monitor.Top));
    }

    UpdateDragAvailability();
  }

  private void ApplyClickThroughStyles()
  {
    var handle = new WindowInteropHelper(this).Handle;
    if (handle == IntPtr.Zero)
    {
      return;
    }

    // WPF already gives an AllowsTransparency window WS_EX_LAYERED and
    // WS_EX_NOACTIVATE; only the click-through default and the
    // tool-window style (keeps the overlay out of Alt-Tab) need adding.
    var style = NativeMethods.GetWindowLongPtr(handle, NativeMethods.GWL_EXSTYLE).ToInt64();
    style |= NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_TOOLWINDOW;

    NativeMethods.SetWindowLongPtr(handle, NativeMethods.GWL_EXSTYLE, new IntPtr(style));
  }

  private void SetClickThrough(bool clickThrough)
  {
    var handle = new WindowInteropHelper(this).Handle;
    if (handle == IntPtr.Zero)
    {
      return;
    }

    var style = NativeMethods.GetWindowLongPtr(handle, NativeMethods.GWL_EXSTYLE).ToInt64();
    style = clickThrough
        ? style | NativeMethods.WS_EX_TRANSPARENT
        : style & ~NativeMethods.WS_EX_TRANSPARENT;

    NativeMethods.SetWindowLongPtr(handle, NativeMethods.GWL_EXSTYLE, new IntPtr(style));
  }

  private void KeepTopmost()
  {
    if (!IsVisible)
    {
      return;
    }

    var handle = new WindowInteropHelper(this).Handle;
    if (handle == IntPtr.Zero)
    {
      return;
    }

    NativeMethods.SetWindowPos(
        handle,
        NativeMethods.HWND_TOPMOST,
        0,
        0,
        0,
        0,
        NativeMethods.SWP_NOMOVE
        | NativeMethods.SWP_NOSIZE
        | NativeMethods.SWP_NOACTIVATE
        | NativeMethods.SWP_NOOWNERZORDER);
  }
}

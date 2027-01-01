using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using SystemMonitor.Interop;
using SystemMonitor.Models;
using SystemMonitor.Services;
using SystemMonitor.ViewModels;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace SystemMonitor;

public partial class MainWindow : Window
{
  private const double MenuSidebarWidth = 322;
  private const double MinSideBySideContentWidth = 492;
  private const double SideBySideMinWidth = MenuSidebarWidth + MinSideBySideContentWidth;

  private readonly SettingsViewModel _viewModel;

  private bool _forceClose;
  private bool _trayHintShown;
  private bool _hiding;
  private bool _hidingToTray;
  private bool _positioned;
  private bool _loading;
  private bool _loadingShell;

  /// <summary>How long the first show waits for a snapshot before sizing with whatever layout exists.</summary>
  private static readonly TimeSpan FirstShowFallbackDelay = TimeSpan.FromSeconds(5);

  /// <summary>True while the first show is visible but waiting for the first snapshot before sizing.</summary>
  private bool _firstShowSizingPending;

  /// <summary>How long after the first show the window keeps re-fitting as late rows arrive.</summary>
  private const long FirstShowSettleMs = 3000;

  /// <summary>Timestamp (milliseconds) after which first-show settling stops.</summary>
  private long _firstShowSettleUntilTicks;

  /// <summary>True once at least one snapshot has been applied to the view model.</summary>
  private bool _hasSnapshot;

  /// <summary>Completes the deferred first-show sizing if no snapshot arrives in time.</summary>
  private readonly DispatcherTimer _firstShowFallbackTimer;

  // Shell-owned settings (kept in sync with the AppSettings snapshot).
  private bool _minimizeToTrayOnMinimize;
  private bool _alwaysOnTop;
  private string _theme = ThemeCatalog.DefaultName;

  // Snap/move target rect from WM_WINDOWPOSCHANGING: during a cross-monitor
  // snap/move, WM_GETMINMAXINFO can arrive while the window still reports
  // its old monitor, so this proposal picks the right monitor to maximize on.
  private NativeMethods.RECT _pendingWindowPos;
  private bool _hasPendingWindowPos;

  // The work area can be smaller than the full target monitor even when the
  // encoded MINMAXINFO request makes Windows land on the full target size
  // (e.g. a taskbar on a larger secondary monitor). The correction is applied
  // to the maximizing WINDOWPOS proposal and only when it matches the
  // expected full-monitor rect, so normal moves and restores are untouched.
  private bool _hasMaximizeSizeCorrection;
  private int _expectedMaximizedX;
  private int _expectedMaximizedY;
  private int _expectedMaximizedWidth;
  private int _expectedMaximizedHeight;
  private int _maximizeCorrectionWidth;
  private int _maximizeCorrectionHeight;

  // Overlay item drag-reorder state.
  private Point _overlayItemDragStart;
  private OverlayItemOption? _pendingOverlayItemDrag;

  // Hotkey-capture plumbing: the outermost apply's outcome inside a
  // capture is what the capture box reacts to; the revert's nested apply
  // (always successful) must not overwrite it.
  private int _captureDepth;
  private SettingsApplyResult? _captureResult;

  private enum MenuPage
  {
    None,
    Settings,
    Customize,
    About,
    CleanUp
  }

  private MenuPage _activeMenuPage = MenuPage.None;

  /// <summary>Tab waiting to expand once the currently open tab has contracted (tab switching).</summary>
  private MenuPage _pendingMenuPage = MenuPage.None;

  /// <summary>True while the menu panel's open/close width animation is running.</summary>
  private bool _menuAnimating;

  /// <summary>True when the current menu animation is closing the panel.</summary>
  private bool _menuClosing;

  /// <summary>Generation of the current menu animation so a superseded Completed handler cannot clobber a newer one.</summary>
  private int _menuAnimationVersion;

  /// <summary>True while a page panel (Settings / Customize / About) width animation is running.</summary>
  private bool _panelAnimating;

  /// <summary>True when the current page panel animation is closing the panel.</summary>
  private bool _panelClosing;

  /// <summary>Current content-panel width; computed by <see cref="UpdatePanelWidths"/>.</summary>
  private double _sidePanelWidth = 560;

  /// <summary>Client-area width: panels are arranged inside the window frame, so outer ActualWidth would offset them asymmetrically.</summary>
  private double ClientWidth => RootGrid.ActualWidth > 0 ? RootGrid.ActualWidth : ActualWidth;

  /// <summary>True when the menu and panels sit side by side (wide enough in either orientation).</summary>
  private bool IsSideBySideLayout => ClientWidth >= SideBySideMinWidth;

  public MainWindow(SettingsViewModel viewModel, ImageSource? icon)
  {
    InitializeComponent();

    _firstShowFallbackTimer = new DispatcherTimer { Interval = FirstShowFallbackDelay };
    _firstShowFallbackTimer.Tick += FirstShowFallbackTimer_Tick;

    FitToWorkArea();

    _viewModel = viewModel;
    DataContext = _viewModel;

    DataObject.AddPastingHandler(HideOverlayFadeAwayBox, HideOverlayFadeBox_Pasting);
    DataObject.AddPastingHandler(HideOverlayReappearDelayBox, HideOverlayFadeBox_Pasting);

    if (icon is not null)
    {
      Icon = icon;
    }

    _loadingShell = true;
    try
    {
      foreach (var themeName in ThemeCatalog.ThemeNames)
      {
        ThemeCombo.Items.Add(themeName);
      }
      ThemeCombo.SelectedItem = ThemeCatalog.DefaultName;
    }
    finally
    {
      _loadingShell = false;
    }

    MenuVersionText.Text = AppInfo.VersionText;
    LoadShellIntoPanel();

    // Live-apply through the view model's typed change event: each change
    // carries the area it affects, so the app runs only the relevant work.
    _viewModel.SettingsChanged += OnSettingsChanged;

    SizeChanged += (_, _) => UpdatePanelWidths();
    Loaded += MainWindow_Loaded;

    ThemeManager.ThemeChanged += ThemeManager_ThemeChanged;

    UpdateMenuButtonState();
    UpdateMenuTabStates();
    RefreshPawnIoState();
  }

  private void MainWindow_Loaded(object sender, RoutedEventArgs e)
  {
    UpdatePanelWidths();
  }

  // ---------------------------------------------------------------------
  // Window / tray plumbing
  // ---------------------------------------------------------------------

  private void ShowTrayHintOnce()
  {
    if (_trayHintShown) return;
    _trayHintShown = true;
    MinimizedToTray?.Invoke();
  }

  private void HideForMinimizeToTray()
  {
    if (_hidingToTray) return;
    _hidingToTray = true;
    try
    {
      Hide();
      if (WindowState == WindowState.Minimized)
      {
        WindowState = WindowState.Normal;
      }
    }
    finally
    {
      _hidingToTray = false;
    }

    ShowTrayHintOnce();
  }

  /// <summary>Restores the window from the tray and brings it to the front.</summary>
  public void ShowFromTrayOrActivate()
  {
    Show();
    if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
    Activate();
    Focus();
  }

  /// <summary>Closes the window without the minimize-to-tray behaviour (used by tray Exit).</summary>
  public void ForceClose()
  {
    _forceClose = true;
    Close();
  }

  private void OnSettingsChanged(SettingsChangeArea area)
  {
    _captureDepth++;

    try
    {
      var result = ApplySettingsImmediate(area);

      if (_captureDepth == 1)
      {
        // Record only the outermost apply's outcome in this chain.
        _captureResult = result;
      }
    }
    finally
    {
      _captureDepth--;
    }

  }

  /// <summary>
  /// Applies the settings in the given change area and returns the
  /// outcome: a failure to revert to, or a warning to show after a
  /// successful in-memory apply.
  /// </summary>
  public Func<AppSettings, SettingsChangeArea, SettingsApplyResult>? SaveRequested { get; set; }

  public event Action? RestartElevatedRequested;

  public event Action? MinimizedToTray;

  /// <summary>Raised when closing the window should shut the whole app down.</summary>
  public event Action? ExitRequested;

  /// <summary>
  /// Raised before PawnIO is uninstalled so the hardware monitor can release
  /// its driver handle and let the uninstaller stop/unload the driver.
  /// </summary>
  public event Action? HardwarePauseRequested;

  /// <summary>
  /// Raised after a PawnIO install/uninstall finishes so the hardware monitor
  /// can re-open and re-enumerate sensors.
  /// </summary>
  public event Action? HardwareRefreshRequested;

  public bool AllowClose { get; set; }

  public void ShowSettings(AppSettings settings)
  {
    _loading = true;

    try
    {
      _viewModel.RefreshMonitors();
      _viewModel.LoadFrom(settings);
    }
    finally
    {
      _loading = false;
    }

    _minimizeToTrayOnMinimize = settings.MinimizeToTrayOnMinimize;
    _alwaysOnTop = settings.AlwaysOnTop;
    _theme = ThemeCatalog.Normalize(settings.Theme);
    LoadShellIntoPanel();

    if (!_positioned)
    {
      // Hide the default-height window until the first snapshot has been laid
      // out, so the sizing pass measures every row that will be shown.
      Opacity = 0;

      try
      {
        Show();
      }
      catch
      {
        // The tray menu can try again.
      }

      if (_hasSnapshot)
      {
        CompleteFirstShowSizing();
      }
      else
      {
        _firstShowSizingPending = true;
        if (!_firstShowFallbackTimer.IsEnabled)
        {
          _firstShowFallbackTimer.Start();
        }
      }
    }

    // Ensure window is in a valid state before showing
    if (WindowState == WindowState.Minimized)
    {
      WindowState = WindowState.Normal;
    }

    if (!IsVisible)
    {
      try
      {
        Show();
      }
      catch
      {
        // The tray menu can try again.
      }
    }

    // Use Dispatcher to ensure window is fully loaded before activating
    Dispatcher.BeginInvoke(new Action(() =>
    {
      try
      {
        Activate();
        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero)
        {
          NativeMethods.SetForegroundWindow(handle);
        }
      }
      catch
      {
        // The window is already visible; activation is best effort.
      }
    }), DispatcherPriority.Loaded);
  }

  /// <summary>
  /// Sizes the window to its content on the first show: the full content when it
  /// fits in the work area, otherwise down to the first live-monitoring card.
  /// Keeps the current height when layout is not ready yet.
  /// </summary>
  private void ApplyFirstShowHeight()
  {
    if (RootGrid.ActualHeight <= 0 || StatusCard.ActualHeight <= 0)
    {
      return;
    }

    var chrome = ActualHeight - RootGrid.ActualHeight;
    if (chrome <= 0)
    {
      return;
    }

    var headerHeight = AppHeader.ActualHeight;
    var fullContentHeight = StatusContent.DesiredSize.Height;
    var firstCardHeight = StatusContent.Margin.Top + StatusCard.ActualHeight + StatusContent.Margin.Bottom;
    var workAreaHeight = SystemParameters.WorkArea.Height;

    Height = InitialWindowSizing.ComputeHeight(
        fullContentHeight,
        firstCardHeight,
        headerHeight,
        chrome,
        workAreaHeight,
        MinHeight);
  }

  /// <summary>
  /// Completes the deferred first-show sizing: measures the layout (now including
  /// the first snapshot's rows), sizes the window, centers it on the work area and
  /// reveals it. Does nothing while the window is not visible, keeping the sizing
  /// pending for the next show.
  /// </summary>
  private void CompleteFirstShowSizing()
  {
    if (!IsVisible)
    {
      return;
    }

    _firstShowFallbackTimer.Stop();
    _firstShowSizingPending = false;

    UpdateLayout();
    ApplyFirstShowHeight();
    CenterOnWorkArea();

    _firstShowSettleUntilTicks = Environment.TickCount64 + FirstShowSettleMs;
    _positioned = true;
    Opacity = 1;
  }

  /// <summary>Centers the window on the current work area.</summary>
  private void CenterOnWorkArea()
  {
    var area = SystemParameters.WorkArea;
    Left = area.Left + Math.Max(0, (area.Width - Width) / 2);
    Top = area.Top + Math.Max(0, (area.Height - Height) / 2);
  }

  /// <summary>Fallback for the first show: sizes with whatever layout exists if no snapshot arrives.</summary>
  private void FirstShowFallbackTimer_Tick(object? sender, EventArgs e)
  {
    _firstShowFallbackTimer.Stop();
    if (IsVisible)
    {
      CompleteFirstShowSizing();
    }
  }

  /// <summary>Applies a monitor snapshot and completes any pending first-show sizing.</summary>
  public void UpdateSnapshot(SystemSnapshot snapshot)
  {
    _viewModel.UpdateSnapshot(snapshot);
    _hasSnapshot = true;

    if (_firstShowSizingPending && IsVisible)
    {
      CompleteFirstShowSizing();
      return;
    }

    // While the first show is still settling, a row that only appears on a
    // later snapshot (e.g. a sensor that reports after the first tick) would
    // clip the card, so re-fit the height before the user resizes the window.
    if (_positioned && IsVisible && Environment.TickCount64 < _firstShowSettleUntilTicks)
    {
      UpdateLayout();
      var previousHeight = Height;
      ApplyFirstShowHeight();
      if (Math.Abs(Height - previousHeight) > 0.5)
      {
        CenterOnWorkArea();
      }
    }
  }

  /// <summary>Aligns the overlay display dropdown with an external change, e.g. the switch-monitor hotkey.</summary>
  public void SyncMonitorSelection(AppSettings settings) => _viewModel.SyncMonitorSelection(settings);

  /// <summary>Aligns the overlay position dropdown with an external change, e.g. the switch-position hotkey.</summary>
  public void SyncPositionSelection(AppSettings settings) => _viewModel.SyncPositionSelection(settings);

  /// <summary>Updates the Custom position label after the overlay is dragged.</summary>
  public void SyncCustomPosition(int x, int y) => _viewModel.UpdateCustomPosition(x, y);

  /// <summary>Aligns the Start-with-Windows checkbox with a background apply result, without re-applying.</summary>
  public void SyncStartWithWindows(bool enabled) => _viewModel.SyncStartWithWindows(enabled);

  /// <summary>Aligns the Show Overlay toggle with the overlay's live visibility (tray/hotkey/startup).</summary>
  public void SyncOverlayVisible(bool visible) => _viewModel.SyncOverlayVisible(visible);

  /// <summary>Disables the Start-with-Windows checkbox while its background update runs.</summary>
  public void SetStartWithWindowsBusy(bool busy) => _viewModel.IsApplyingStartupSetting = busy;

  /// <summary>Shows a non-fatal settings message (e.g. a failed background save) in the settings panel.</summary>
  public void ShowSettingsError(string? message) => _viewModel.ErrorMessage = message;

  public void ShowSaving() => _viewModel.SetSavePending();

  public void ShowSaved() => _viewModel.SetSaveSucceeded();

  public void ShowSaveFailed(string? message) => _viewModel.SetSaveFailed(message);

  /// <summary>
  /// Restores the whole view model from the app's live settings after a
  /// failed apply, without raising a settings change: no re-apply runs and
  /// nothing that never went live gets adopted or persisted.
  /// </summary>
  public void RestoreSettings(AppSettings settings)
  {
    _viewModel.RestoreFrom(settings);
    _minimizeToTrayOnMinimize = settings.MinimizeToTrayOnMinimize;
    _alwaysOnTop = settings.AlwaysOnTop;
    _theme = ThemeCatalog.Normalize(settings.Theme);
    LoadShellIntoPanel();
  }

  public void HideToTray()
  {
    if (_hiding)
    {
      return;
    }

    _hiding = true;

    try
    {
      Hide();

      if (WindowState == WindowState.Minimized)
      {
        WindowState = WindowState.Normal;
      }

      MinimizedToTray?.Invoke();
    }
    finally
    {
      _hiding = false;
    }
  }

  private static void ApplyShellFields(AppSettings settings, bool minimizeToTrayOnMinimize, bool alwaysOnTop, string theme)
  {
    settings.MinimizeToTrayOnMinimize = minimizeToTrayOnMinimize;
    settings.AlwaysOnTop = alwaysOnTop;
    settings.Theme = theme;
  }

  private void SaveShellSettings(SettingsChangeArea area)
  {
    if (_loading) return;

    var settings = _viewModel.ToSettings();
    ApplyShellFields(settings, _minimizeToTrayOnMinimize, _alwaysOnTop, _theme);
    var result = SaveRequested?.Invoke(settings, area) ?? SettingsApplyResult.Success;
    _viewModel.ErrorMessage = result.IsSuccess ? result.Warning : result.Error;
  }

  private SettingsApplyResult ApplySettingsImmediate(SettingsChangeArea area)
  {
    if (_loading || _viewModel.IsApplyingSuspended)
    {
      return SettingsApplyResult.Success;
    }

    var settings = _viewModel.ToSettings();
    ApplyShellFields(settings, _minimizeToTrayOnMinimize, _alwaysOnTop, _theme);
    var result = SaveRequested?.Invoke(settings, area) ?? SettingsApplyResult.Success;

    if (result.IsSuccess)
    {
      // Includes warning-only outcomes (applied in memory, save deferred
      // or failed): everything is live, so only show any warning.
      _viewModel.ErrorMessage = result.Warning;
    }
    else
    {
      // The app already restored the whole view model from its live
      // settings before returning the failure (nothing was adopted or
      // persisted), so only the failure message remains to show. The
      // restore raises no settings change, so no nested apply runs.
      _viewModel.ErrorMessage = result.Error;
    }

    return result;
  }

  protected override void OnSourceInitialized(EventArgs e)
  {
    base.OnSourceInitialized(e);

    try
    {
      WindowTheme.ApplyTitleBar(this);
    }
    catch
    {
      // Dark title bars are only available on Windows 10 1809+.
    }

    if (PresentationSource.FromVisual(this) is HwndSource source)
    {
      source.AddHook(WndProc);
    }
  }

  private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
  {
    if (msg == NativeMethods.WM_WINDOWPOSCHANGING)
    {
      // Remember where the window is about to go: during a cross-monitor
      // snap/move, WM_GETMINMAXINFO can arrive while the window still
      // reports its old monitor.
      var position = Marshal.PtrToStructure<NativeMethods.WINDOWPOS>(lParam);
      if (position.cx > 0 && position.cy > 0)
      {
        _pendingWindowPos = new NativeMethods.RECT
        {
          Left = position.x,
          Top = position.y,
          Right = position.x + position.cx,
          Bottom = position.y + position.cy
        };
        _hasPendingWindowPos = true;
      }

      if (_hasMaximizeSizeCorrection &&
          (position.flags & NativeMethods.SWP_STATECHANGED) != 0 &&
          position.x == _expectedMaximizedX &&
          position.y == _expectedMaximizedY &&
          position.cx == _expectedMaximizedWidth &&
          position.cy == _expectedMaximizedHeight &&
          (NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_STYLE).ToInt64() &
              NativeMethods.WS_MAXIMIZE) != 0)
      {
        position.cx += _maximizeCorrectionWidth;
        position.cy += _maximizeCorrectionHeight;
        position.flags &= ~NativeMethods.SWP_NOSIZE;
        Marshal.StructureToPtr(position, lParam, false);
        _hasMaximizeSizeCorrection = false;
      }
    }
    else if (msg == NativeMethods.WM_WINDOWPOSCHANGED)
    {
      // The move is done: never let a stale proposal guide a later maximize.
      _hasPendingWindowPos = false;
      _hasMaximizeSizeCorrection = false;
    }
    else if (msg == NativeMethods.WM_GETMINMAXINFO)
    {
      ApplyMaximizedBounds(hwnd, lParam);
    }

    return IntPtr.Zero;
  }

  /// <summary>
  /// Constrains maximize to the single monitor the window is heading to.
  /// Only the maximize geometry is adjusted here; the window is never
  /// repositioned with SetWindowPos afterwards because doing that to a
  /// maximized window breaks the OS drag-to-restore gesture (notably on
  /// secondary monitors), leaving the window stuck maximized.
  /// </summary>
  private void ApplyMaximizedBounds(IntPtr hwnd, IntPtr lParam)
  {
    var monitor = IntPtr.Zero;

    if (_hasPendingWindowPos)
    {
      var proposed = _pendingWindowPos;
      _hasPendingWindowPos = false;
      monitor = NativeMethods.MonitorFromRect(ref proposed, NativeMethods.MONITOR_DEFAULTTONEAREST);
    }

    if (monitor == IntPtr.Zero)
    {
      monitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
    }

    if (monitor == IntPtr.Zero)
    {
      return;
    }

    var info = new NativeMethods.MONITORINFO
    {
      cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>()
    };

    if (!NativeMethods.GetMonitorInfo(monitor, ref info))
    {
      return;
    }

    var primaryInfo = info;
    var primary = NativeMethods.MonitorFromPoint(
        new NativeMethods.POINT { X = 0, Y = 0 },
        NativeMethods.MONITOR_DEFAULTTOPRIMARY);
    if (primary != IntPtr.Zero)
    {
      var candidate = new NativeMethods.MONITORINFO
      {
        cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>()
      };
      if (NativeMethods.GetMonitorInfo(primary, ref candidate))
      {
        primaryInfo = candidate;
      }
    }

    var bounds = MaximizedBounds.Compute(info.rcMonitor, info.rcWork, primaryInfo.rcMonitor);
    var mmi = Marshal.PtrToStructure<NativeMethods.MINMAXINFO>(lParam);
    mmi.ptMaxPosition.X = bounds.X;
    mmi.ptMaxPosition.Y = bounds.Y;
    mmi.ptMaxSize.X = bounds.MaxWidth;
    mmi.ptMaxSize.Y = bounds.MaxHeight;
    Marshal.StructureToPtr(mmi, lParam, true);

    if (bounds.CorrectionWidth != 0 || bounds.CorrectionHeight != 0)
    {
      _hasMaximizeSizeCorrection = true;
      _expectedMaximizedX = info.rcMonitor.Left + bounds.X;
      _expectedMaximizedY = info.rcMonitor.Top + bounds.Y;
      _expectedMaximizedWidth = info.rcMonitor.Right - info.rcMonitor.Left;
      _expectedMaximizedHeight = info.rcMonitor.Bottom - info.rcMonitor.Top;
      _maximizeCorrectionWidth = bounds.CorrectionWidth;
      _maximizeCorrectionHeight = bounds.CorrectionHeight;
    }
    else
    {
      _hasMaximizeSizeCorrection = false;
    }
  }

  private void FitToWorkArea()
  {
    var area = SystemParameters.WorkArea;

    if (area.Width > 0 && area.Height > 0)
    {
      Width = Math.Min(Width, area.Width);
      Height = Math.Min(Height, area.Height);
    }
  }

  protected override void OnStateChanged(EventArgs e)
  {
    base.OnStateChanged(e);

    if (WindowState == WindowState.Minimized && _minimizeToTrayOnMinimize && !_hidingToTray)
    {
      HideForMinimizeToTray();
    }
  }

  protected override void OnClosing(CancelEventArgs e)
  {
    if (AllowClose || _forceClose)
    {
      base.OnClosing(e);
      return;
    }

    e.Cancel = true;

    if (_viewModel.MinimizeOnClose)
    {
      // Tray on minimize enabled: closing hides to the tray as well.
      // Otherwise only minimize-on-close is enabled: minimize to the taskbar.
      if (_minimizeToTrayOnMinimize)
      {
        HideToTray();
      }
      else
      {
        WindowState = WindowState.Minimized;
      }
      return;
    }

    // Defer shutdown so the window finishes this closing pass first.
    Dispatcher.BeginInvoke(new Action(() => ExitRequested?.Invoke()));
  }

  protected override void OnClosed(EventArgs e)
  {
    // Detach from the long-lived view model so a closed window's handlers
    // cannot keep it (or fire applies) alive.
    _viewModel.SettingsChanged -= OnSettingsChanged;
    ThemeManager.ThemeChanged -= ThemeManager_ThemeChanged;

    base.OnClosed(e);
  }

  // ---------------------------------------------------------------------
  // Menu panel animation
  // ---------------------------------------------------------------------

  /// <summary>Target width the menu panel expands to (322px sidebar, or the full client width in narrow layout).</summary>
  private double MenuPanelTargetWidth()
  {
    var width = IsSideBySideLayout ? MenuSidebarWidth : ClientWidth;
    return width > 0 ? width : MenuSidebarWidth;
  }

  private void MenuBtn_Click(object sender, RoutedEventArgs e)
  {
    // Ignore clicks while the slide animation is running so rapid repeated clicks
    // cannot restart or conflict with the in-flight width animation.
    if (_menuAnimating) return;

    if (MenuPanel.Visibility == Visibility.Visible)
    {
      CloseMenuAndSettings();
      return;
    }

    // Opening the menu only slides the sidebar in; a tab opens when the user picks it.
    ShowMenuPanel();
    UpdateMenuButtonState();
    UpdateMenuTabStates();
  }

  /// <summary>Shows the menu panel with a leftward width slide (0 → sidebar/page width, EaseOut, 180 ms).</summary>
  private void ShowMenuPanel(bool animate = true, Action? onShown = null)
  {
    if (MenuPanel.Visibility == Visibility.Visible && !_menuClosing)
    {
      onShown?.Invoke();
      return;
    }

    var version = ++_menuAnimationVersion;
    var targetWidth = MenuPanelTargetWidth();
    if (!animate)
    {
      _menuAnimating = false;
      _menuClosing = false;
      MenuPanel.BeginAnimation(WidthProperty, null);
      MenuPanel.Width = targetWidth;
      MenuPanel.Visibility = Visibility.Visible;
      onShown?.Invoke();
      return;
    }

    _menuAnimating = true;
    _menuClosing = false;
    MenuPanel.BeginAnimation(WidthProperty, null);
    MenuPanel.Width = 0;
    MenuPanel.Visibility = Visibility.Visible;
    var showAnimation = new DoubleAnimation(0, targetWidth, TimeSpan.FromMilliseconds(180))
    {
      EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
    };
    showAnimation.Completed += (_, _) =>
    {
      if (version != _menuAnimationVersion) return;
      _menuAnimating = false;
      _menuClosing = false;
      MenuPanel.BeginAnimation(WidthProperty, null);
      MenuPanel.Width = MenuPanelTargetWidth();
      UpdateMenuButtonState();
      onShown?.Invoke();
    };
    MenuPanel.BeginAnimation(WidthProperty, showAnimation);
  }

  /// <summary>Hides the menu panel with a rightward width slide (ActualWidth → 0, EaseIn, 150 ms), then collapses it.</summary>
  private void HideMenuPanel(bool animate = true)
  {
    if (MenuPanel.Visibility != Visibility.Visible) return;

    if (!animate)
    {
      _menuAnimationVersion++;
      _menuAnimating = false;
      _menuClosing = false;
      MenuPanel.BeginAnimation(WidthProperty, null);
      MenuPanel.Width = MenuPanelTargetWidth();
      MenuPanel.Visibility = Visibility.Collapsed;
      UpdateMenuButtonState();
      return;
    }

    // Already sliding out: let that animation finish instead of restarting it.
    if (_menuAnimating && _menuClosing) return;

    var currentWidth = MenuPanel.ActualWidth > 0 ? MenuPanel.ActualWidth : MenuPanel.Width;
    if (double.IsNaN(currentWidth) || currentWidth <= 0) currentWidth = MenuPanelTargetWidth();
    var version = ++_menuAnimationVersion;
    _menuAnimating = true;
    _menuClosing = true;
    var hideAnimation = new DoubleAnimation(currentWidth, 0, TimeSpan.FromMilliseconds(150))
    {
      EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn }
    };
    hideAnimation.Completed += (_, _) =>
    {
      if (version != _menuAnimationVersion) return;
      _menuAnimating = false;
      _menuClosing = false;
      MenuPanel.BeginAnimation(WidthProperty, null);
      MenuPanel.Width = MenuPanelTargetWidth();
      MenuPanel.Visibility = Visibility.Collapsed;
      UpdateMenuButtonState();
    };
    MenuPanel.BeginAnimation(WidthProperty, hideAnimation);
  }

  /// <summary>Shows the menu panel if it is hidden (or still sliding out) for a direct tab/panel open path.</summary>
  private void ShowMenuPanelIfHidden()
  {
    if (MenuPanel.Visibility == Visibility.Visible && !_menuClosing) return;
    ShowMenuPanel();
  }

  private void CloseMenuAndSettings()
  {
    CancelPendingPanelShow();

    // Two-tier retraction: when a page panel is expanded it contracts first, and only
    // once it has fully retracted does the menu itself slide away. With no panel open
    // the menu closes straight away.
    Action closeMenu = () => HideMenuPanel(animate: true);
    switch (_activeMenuPage)
    {
      case MenuPage.Settings: HideSettingsPanel(animate: true, onHidden: closeMenu); break;
      case MenuPage.Customize: HideCustomizePanel(animate: true, onHidden: closeMenu); break;
      case MenuPage.About: HideAboutPanel(animate: true, onHidden: closeMenu); break;
      case MenuPage.CleanUp: HideCleanUpPanel(animate: true, onHidden: closeMenu); break;
      default: closeMenu(); break;
    }

    UpdateMenuTabStates();
  }

  /// <summary>The header menu button stays in place while the menu is open, shown bright/highlighted.</summary>
  private void UpdateMenuButtonState()
  {
    var open = MenuPanel.Visibility == Visibility.Visible;
    MenuBtn.Background = (Brush)FindResource(open ? "AccentBrush" : "CardHoverBrush");
    MenuBtn.Foreground = (Brush)FindResource(open ? "AccentForegroundBrush" : "TextBrush");
    MenuBtn.FontWeight = open ? FontWeights.SemiBold : FontWeights.Normal;
  }

  /// <summary>Highlights the menu tab whose page is currently open.</summary>
  private void UpdateMenuTabStates()
  {
    ApplyMenuTabState(SettingsTab, _activeMenuPage == MenuPage.Settings,
        "TabSettingsBrush", "TabSettingsBorderBrush");
    ApplyMenuTabState(CustomizeTab, _activeMenuPage == MenuPage.Customize,
        "TabStatusBrush", "TabStatusBorderBrush");
    ApplyMenuTabState(AboutTab, _activeMenuPage == MenuPage.About,
        "TabAboutBrush", "TabAboutBorderBrush");
    ApplyMenuTabState(CleanUpTab, _activeMenuPage == MenuPage.CleanUp,
        "TabCleanUpBrush", "TabCleanUpBorderBrush");
  }

  private void ApplyMenuTabState(Button tab, bool active, string activeBackgroundKey, string activeBorderKey)
  {
    tab.Background = (Brush)FindResource(active ? activeBackgroundKey : "TabInactiveBrush");
    tab.BorderBrush = active ? (Brush)FindResource(activeBorderKey) : Brushes.Transparent;
    tab.Foreground = (Brush)FindResource(active ? "TextBrush" : "LabelBrush");
  }

  /// <summary>Re-applies code-set theme colours after a theme switch.</summary>
  private void ThemeManager_ThemeChanged()
  {
    if (!Dispatcher.CheckAccess())
    {
      Dispatcher.BeginInvoke(new Action(ThemeManager_ThemeChanged));
      return;
    }

    UpdateMenuButtonState();
    UpdateMenuTabStates();
  }

  // ---------------------------------------------------------------------
  // Page panel animation (Settings / Customize / About)
  // ---------------------------------------------------------------------

  /// <summary>
  /// Layout modes. When the window is wide enough the menu keeps its fixed sidebar width
  /// and a content panel fills the space to its left. Narrower windows fall back to
  /// full-width pages so the content stays readable, with the tab-header ✕ returning to the menu.
  /// </summary>
  private void UpdatePanelWidths()
  {
    var clientWidth = ClientWidth;
    if (clientWidth <= 0) return;

    var sideBySide = IsSideBySideLayout;
    var menuWidth = sideBySide ? MenuSidebarWidth : clientWidth;
    // While the menu's width is animating, let the animation own MenuPanel.Width and
    // lay the content panels out against the logical target width instead of the
    // intermediate animated value.
    if (!_menuAnimating)
    {
      MenuPanel.Width = menuWidth;
    }

    if (sideBySide)
    {
      _sidePanelWidth = Math.Max(0, clientWidth - menuWidth);
      var menuOffset = new Thickness(0, 0, menuWidth, 0);
      SettingsPanel.Margin = menuOffset;
      CustomizePanel.Margin = menuOffset;
      AboutPanel.Margin = menuOffset;
      CleanUpPanel.Margin = menuOffset;
    }
    else
    {
      _sidePanelWidth = clientWidth;
      SettingsPanel.Margin = new Thickness(0);
      CustomizePanel.Margin = new Thickness(0);
      AboutPanel.Margin = new Thickness(0);
      CleanUpPanel.Margin = new Thickness(0);
    }

    SettingsPanel.Width = _sidePanelWidth;
    CustomizePanel.Width = _sidePanelWidth;
    AboutPanel.Width = _sidePanelWidth;
    CleanUpPanel.Width = _sidePanelWidth;
  }

  private void MenuSettings_Click(object sender, RoutedEventArgs e)
  {
    if (IsMenuPageOpen(MenuPage.Settings))
    {
      CloseSettings_Click(sender, e);
      return;
    }

    ShowMenuPage(MenuPage.Settings);
  }

  private void MenuCustomize_Click(object sender, RoutedEventArgs e)
  {
    if (IsMenuPageOpen(MenuPage.Customize))
    {
      CloseCustomize_Click(sender, e);
      return;
    }

    ShowMenuPage(MenuPage.Customize);
  }

  private void MenuAbout_Click(object sender, RoutedEventArgs e)
  {
    if (IsMenuPageOpen(MenuPage.About))
    {
      CloseAbout_Click(sender, e);
      return;
    }

    ShowMenuPage(MenuPage.About);
  }

  private void MenuCleanUp_Click(object sender, RoutedEventArgs e)
  {
    if (IsMenuPageOpen(MenuPage.CleanUp))
    {
      CloseCleanUpPanel_Click(sender, e);
      return;
    }

    ShowMenuPage(MenuPage.CleanUp);
  }

  private void CloseSettings_Click(object sender, RoutedEventArgs e)
  {
    CancelPendingPanelShow();
    HideSettingsPanel(animate: true, onHidden: ShowPendingPanel);
  }

  private void CloseCustomize_Click(object sender, RoutedEventArgs e)
  {
    CancelPendingPanelShow();
    HideCustomizePanel(animate: true, onHidden: ShowPendingPanel);
  }

  private void CloseAbout_Click(object sender, RoutedEventArgs e)
  {
    CancelPendingPanelShow();
    HideAboutPanel(animate: true, onHidden: ShowPendingPanel);
  }

  private void CloseCleanUpPanel_Click(object sender, RoutedEventArgs e)
  {
    CancelPendingPanelShow();
    HideCleanUpPanel(animate: true, onHidden: ShowPendingPanel);
  }

  private void ScanRam_Click(object sender, RoutedEventArgs e) => CleanupWindow.Show(this, CleanupScope.Ram);

  private void ScanStorage_Click(object sender, RoutedEventArgs e) => CleanupWindow.Show(this, CleanupScope.Storage);

  private void CleanTray_Click(object sender, RoutedEventArgs e) => CleanupWindow.Show(this, CleanupScope.SystemTray);

  private void RefreshPawnIoState() => _viewModel.SetPawnIoVersion(PrerequisiteService.GetPawnIoVersion());

  private async void PawnIoAction_Click(object sender, RoutedEventArgs e)
  {
    if (_viewModel.IsPawnIoBusy) return;

    var installed = _viewModel.IsPawnIoInstalled;
    var heading = installed ? "Uninstall PawnIO?" : "Install PawnIO?";
    var message = installed
        ? "System Monitor will run \"winget uninstall namazso.PawnIO\". CPU temperature and clock speed stay hidden until PawnIO is installed again."
        : "System Monitor will run \"winget install namazso.PawnIO\" to install the PawnIO kernel driver. Restart System Monitor afterwards to show CPU temperature and clock speed.";
    if (!ConfirmDialog.Show(this, heading, message)) return;

    _viewModel.SetPawnIoBusy(true);
    _viewModel.SetPawnIoMessage(null);
    if (installed) { HardwarePauseRequested?.Invoke(); }
    try
    {
      var result = installed
          ? await PrerequisiteService.UninstallPawnIoAsync()
          : await PrerequisiteService.InstallPawnIoAsync();
      _viewModel.SetPawnIoMessage(result.Message);
    }
    finally
    {
      _viewModel.SetPawnIoBusy(false);
      RefreshPawnIoState();
      HardwareRefreshRequested?.Invoke();
    }
  }

  /// <summary>
  /// Esc closes the open menu page (mirroring its header ✕ button) or, when no page is
  /// open, closes the menu itself.
  /// </summary>
  private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
  {
    if (e.Key != Key.Escape) return;

    // A dropdown consumes the first Esc to close itself before the page closes.
    if (ThemeCombo.IsDropDownOpen || Keyboard.FocusedElement is ComboBox { IsDropDownOpen: true })
    {
      return;
    }

    if (_activeMenuPage == MenuPage.None)
    {
      var hadPendingPage = _pendingMenuPage != MenuPage.None;
      if (hadPendingPage) CancelPendingPanelShow();

      if (MenuPanel.Visibility == Visibility.Visible && !_menuClosing)
      {
        CloseMenuAndSettings();
        e.Handled = true;
      }
      else if (hadPendingPage)
      {
        e.Handled = true;
      }

      return;
    }

    e.Handled = true;
    switch (_activeMenuPage)
    {
      case MenuPage.Settings: CloseSettings_Click(this, e); break;
      case MenuPage.Customize: CloseCustomize_Click(this, e); break;
      case MenuPage.About: CloseAbout_Click(this, e); break;
      case MenuPage.CleanUp: CloseCleanUpPanel_Click(this, e); break;
    }
  }

  /// <summary>Drops a deferred tab show (superseded by a direct show, a tab ✕, or closing the menu).</summary>
  private void CancelPendingPanelShow()
  {
    _pendingMenuPage = MenuPage.None;
  }

  /// <summary>Expands the tab deferred by a tab switch, once the previous tab has fully contracted.</summary>
  private void ShowPendingPanel()
  {
    var page = _pendingMenuPage;
    CancelPendingPanelShow();
    if (page == MenuPage.None) return;
    OpenPanel(page);
  }

  private void ShowMenuPage(MenuPage page)
  {
    if (_activeMenuPage == page) return;
    if (IsMenuPageOpen(page)) return;

    // A panel is still sliding out: remember the latest selection and open it once done.
    if (_panelAnimating && _panelClosing)
    {
      _pendingMenuPage = page;
      return;
    }

    if (_activeMenuPage != MenuPage.None)
    {
      _pendingMenuPage = page;
      switch (_activeMenuPage)
      {
        case MenuPage.Settings: HideSettingsPanel(animate: true, onHidden: ShowPendingPanel); break;
        case MenuPage.Customize: HideCustomizePanel(animate: true, onHidden: ShowPendingPanel); break;
        case MenuPage.About: HideAboutPanel(animate: true, onHidden: ShowPendingPanel); break;
        case MenuPage.CleanUp: HideCleanUpPanel(animate: true, onHidden: ShowPendingPanel); break;
      }
      return;
    }

    CancelPendingPanelShow();
    OpenPanel(page);
  }

  private void OpenPanel(MenuPage page)
  {
    CancelPendingPanelShow();

    HideSettingsPanel(animate: false);
    HideCustomizePanel(animate: false);
    HideAboutPanel(animate: false);
    HideCleanUpPanel(animate: false);

    if (page == MenuPage.Settings)
    {
      LoadShellIntoPanel();
    }

    if (page == MenuPage.About)
    {
      RefreshPawnIoState();
    }

    _activeMenuPage = page;
    UpdatePanelWidths();

    // Opens anchored to the menu's left edge and expands leftwards.
    ShowMenuPanelIfHidden();
    var panel = PanelFor(page);
    if (panel is null) return;

    panel.Visibility = Visibility.Visible;
    _panelAnimating = true;
    _panelClosing = false;
    var showAnimation = new DoubleAnimation(0, _sidePanelWidth, TimeSpan.FromMilliseconds(180))
    {
      EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
    };
    // Detach on completion: a held animation value would mask later Width
    // assignments, so the panel would stay frozen at its open-time width.
    showAnimation.Completed += (_, _) =>
    {
      _panelAnimating = false;
      _panelClosing = false;
      panel.BeginAnimation(WidthProperty, null);
      panel.Width = _sidePanelWidth;
    };
    panel.BeginAnimation(WidthProperty, showAnimation);
    UpdateMenuButtonState();
    UpdateMenuTabStates();
  }

  private Border? PanelFor(MenuPage page) => page switch
  {
    MenuPage.Settings => SettingsPanel,
    MenuPage.Customize => CustomizePanel,
    MenuPage.About => AboutPanel,
    MenuPage.CleanUp => CleanUpPanel,
    _ => null
  };

  /// <summary>True when the menu item for <paramref name="page"/> is currently open.</summary>
  private bool IsMenuPageOpen(MenuPage page) =>
      _activeMenuPage == page || PanelFor(page)?.Visibility == Visibility.Visible;

  private void HideSettingsPanel(bool animate = true, Action? onHidden = null) =>
      HidePanel(SettingsPanel, MenuPage.Settings, animate, onHidden);

  private void HideCustomizePanel(bool animate = true, Action? onHidden = null) =>
      HidePanel(CustomizePanel, MenuPage.Customize, animate, onHidden);

  private void HideAboutPanel(bool animate = true, Action? onHidden = null) =>
      HidePanel(AboutPanel, MenuPage.About, animate, onHidden);

  private void HideCleanUpPanel(bool animate = true, Action? onHidden = null) =>
      HidePanel(CleanUpPanel, MenuPage.CleanUp, animate, onHidden);

  private void HidePanel(Border panel, MenuPage page, bool animate, Action? onHidden)
  {
    if (_activeMenuPage == page)
    {
      _activeMenuPage = MenuPage.None;
      UpdateMenuTabStates();
    }

    if (panel.Visibility != Visibility.Visible)
    {
      onHidden?.Invoke();
      return;
    }

    if (!animate)
    {
      _panelAnimating = false;
      _panelClosing = false;
      panel.BeginAnimation(WidthProperty, null);
      panel.Width = _sidePanelWidth;
      panel.Visibility = Visibility.Collapsed;
      onHidden?.Invoke();
      return;
    }

    // Already sliding out: let that animation finish instead of restarting it.
    if (_panelAnimating && _panelClosing)
    {
      return;
    }

    _panelAnimating = true;
    _panelClosing = true;
    var animation = new DoubleAnimation(panel.ActualWidth, 0, TimeSpan.FromMilliseconds(150))
    {
      EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn }
    };
    animation.Completed += (_, _) =>
    {
      panel.Visibility = Visibility.Collapsed;
      panel.BeginAnimation(WidthProperty, null);
      panel.Width = _sidePanelWidth;
      _panelAnimating = false;
      _panelClosing = false;
      onHidden?.Invoke();
    };
    panel.BeginAnimation(WidthProperty, animation);
  }

  // ---------------------------------------------------------------------
  // Settings page
  // ---------------------------------------------------------------------

  private void LoadShellIntoPanel()
  {
    _loadingShell = true;
    try
    {
      MinimizeToTrayCheck.IsChecked = _minimizeToTrayOnMinimize;
      AlwaysOnTopCheck.IsChecked = _alwaysOnTop;
      var normalized = ThemeCatalog.Normalize(_theme);
      _theme = normalized;
      string? match = null;
      foreach (var name in ThemeCatalog.ThemeNames)
      {
        if (string.Equals(name, normalized, StringComparison.OrdinalIgnoreCase))
        {
          match = name;
          break;
        }
      }
      ThemeCombo.SelectedItem = match ?? ThemeCatalog.DefaultName;
    }
    finally
    {
      _loadingShell = false;
    }
  }

  private void BehaviorCheck_Changed(object sender, RoutedEventArgs e)
  {
    if (_loading || _loadingShell) return;

    var minimizeToTray = MinimizeToTrayCheck.IsChecked == true;
    var alwaysOnTop = AlwaysOnTopCheck.IsChecked == true;
    if (minimizeToTray == _minimizeToTrayOnMinimize && alwaysOnTop == _alwaysOnTop) return;

    _minimizeToTrayOnMinimize = minimizeToTray;
    _alwaysOnTop = alwaysOnTop;
    SaveShellSettings(SettingsChangeArea.General);
  }

  private void ThemeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
  {
    if (_loading || _loadingShell) return;
    if (ThemeCombo.SelectedItem is not string selected) return;

    var normalized = ThemeCatalog.Normalize(selected);
    if (string.Equals(normalized, _theme, StringComparison.OrdinalIgnoreCase)) return;

    _theme = normalized;
    ThemeManager.Apply(_theme);
    SaveShellSettings(SettingsChangeArea.Appearance);
  }

  private void RestoreSettingsDefaults_Click(object sender, RoutedEventArgs e)
  {
    if (!ConfirmDialog.Show(
            this,
            "Restore all defaults?",
            "This will reset startup, tray, window, theme, overlay, hotkeys and colours to their defaults."))
    {
      return;
    }

    _minimizeToTrayOnMinimize = false;
    _alwaysOnTop = false;
    _theme = ThemeCatalog.DefaultName;

    // Startup apply is queued and gated via ResetToDefaults() -> SettingsChangeArea.All (off UI thread, under _startupGate, with revert on error).
    ThemeManager.Apply(_theme);
    LoadShellIntoPanel();

    _viewModel.ResetToDefaults();
  }

  private void RestoreCustomizeDefaults_Click(object sender, RoutedEventArgs e)
  {
    if (!ConfirmDialog.Show(
            this,
            "Restore customization defaults?",
            "This restores the overlay display, position, colours, items and hotkeys, and resets startup and window options to their defaults."))
    {
      return;
    }

    _minimizeToTrayOnMinimize = false;
    _alwaysOnTop = false;
    _theme = ThemeCatalog.DefaultName;

    // Startup apply is queued and gated via ResetToDefaults() -> SettingsChangeArea.All (off UI thread, under _startupGate, with revert on error).
    ThemeManager.Apply(_theme);
    LoadShellIntoPanel();

    _viewModel.ResetToDefaults();
  }

  // ---------------------------------------------------------------------
  // Content host actions
  // ---------------------------------------------------------------------

  private void RestartElevated_Click(object sender, RoutedEventArgs e) =>
      RestartElevatedRequested?.Invoke();

  // ---------------------------------------------------------------------
  // Customization page
  // ---------------------------------------------------------------------

  private void GlobalColorSquare_Click(object sender, RoutedEventArgs e)
  {
    if (_viewModel.SelectedColorOption is not { } option)
    {
      return;
    }

    var originalHex = option.Hex;
    OpenColorPicker(
        originalHex,
        hex => _viewModel.SetSelectedColor(hex),
        () => _viewModel.SetSelectedColor(originalHex));
  }

  private void ElementColorSquare_Click(object sender, RoutedEventArgs e)
  {
    if (sender is not FrameworkElement { Tag: string tag })
    {
      return;
    }

    var background = string.Equals(tag, "Back", StringComparison.OrdinalIgnoreCase);
    var brush = background
        ? _viewModel.SelectedElementBackColorBrush
        : _viewModel.SelectedElementColorBrush;
    var initialHex = brush is SolidColorBrush solid
        ? ToPickerHex(solid.Color)
        : "#FFFFFF";
    var previousOverride = _viewModel.SelectedElementColorOverride(background);

    OpenColorPicker(
        initialHex,
        hex => _viewModel.SetSelectedElementColor(hex, background),
        () => _viewModel.RestoreSelectedElementColor(previousOverride, background));
  }

  private static string ToPickerHex(Color color) =>
      color.A == byte.MaxValue
          ? $"#{color.R:X2}{color.G:X2}{color.B:X2}"
          : $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}";

  private void OpenColorPicker(string? initialHex, Action<string> apply, Action restore)
  {
    var picker = new ColorPickerWindow(initialHex, _viewModel.Swatches)
    {
      Owner = this
    };

    picker.ColorChanged += apply;

    if (picker.ShowDialog() != true)
    {
      restore();
    }
  }

  private void ResetSelectedColor_Click(object sender, RoutedEventArgs e) => _viewModel.ResetSelectedColor();

  private void ResetSelectedItemStyle_Click(object sender, RoutedEventArgs e) =>
      _viewModel.ResetSelectedItemStyle();

  private void ResetSelectedItemBar_Click(object sender, RoutedEventArgs e) =>
      _viewModel.ResetSelectedItemBar();

  private void ResetSelectedElement_Click(object sender, RoutedEventArgs e) =>
      _viewModel.ResetSelectedElement();

  private void OverlayItemsList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
  {
    _overlayItemDragStart = e.GetPosition(OverlayItemsList);
    _pendingOverlayItemDrag = null;

    // The checkbox toggles visibility; pressing it must never start a drag.
    if (FindAncestor<CheckBox>(e.OriginalSource as DependencyObject) is not null)
    {
      return;
    }

    if (FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject) is { } container &&
        container.DataContext is OverlayItemOption option)
    {
      _pendingOverlayItemDrag = option;
    }
  }

  private void OverlayItemsList_PreviewMouseMove(object sender, MouseEventArgs e)
  {
    if (e.LeftButton != MouseButtonState.Pressed || _pendingOverlayItemDrag is null)
    {
      return;
    }

    var position = e.GetPosition(OverlayItemsList);
    if (Math.Abs(position.X - _overlayItemDragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
        Math.Abs(position.Y - _overlayItemDragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
    {
      return;
    }

    var item = _pendingOverlayItemDrag;
    _pendingOverlayItemDrag = null;
    var orderBeforeDrag = _viewModel.OverlayItems.Select(option => option.Id).ToList();

    // Reordering happens live during DragOver for immediate feedback; the
    // result is only kept (and applied/saved) when the drop succeeds.
    var effect = DragDrop.DoDragDrop(
        OverlayItemsList,
        new DataObject(typeof(OverlayItemOption), item),
        DragDropEffects.Move);

    if (effect == DragDropEffects.Move)
    {
      _viewModel.CommitOverlayItemOrder();
    }
    else
    {
      _viewModel.RestoreOverlayItemOrder(orderBeforeDrag);
    }
  }

  private void OverlayItemsList_DragOver(object sender, DragEventArgs e)
  {
    if (!e.Data.GetDataPresent(typeof(OverlayItemOption)) ||
        e.Data.GetData(typeof(OverlayItemOption)) is not OverlayItemOption source)
    {
      e.Effects = DragDropEffects.None;
      e.Handled = true;
      return;
    }

    e.Effects = DragDropEffects.Move;

    var from = _viewModel.OverlayItems.IndexOf(source);
    var insertion = GetOverlayItemInsertionIndex(e.GetPosition(OverlayItemsList));

    if (from >= 0 && insertion >= 0)
    {
      var to = insertion > from ? insertion - 1 : insertion;

      if (to != from && to >= 0 && to < _viewModel.OverlayItems.Count)
      {
        _viewModel.PreviewMoveOverlayItem(from, to);
      }
    }

    e.Handled = true;
  }

  private void OverlayItemsList_Drop(object sender, DragEventArgs e)
  {
    e.Effects = e.Data.GetDataPresent(typeof(OverlayItemOption))
        ? DragDropEffects.Move
        : DragDropEffects.None;
    e.Handled = true;
  }

  /// <summary>Index to insert at for a drag position (0..count).</summary>
  private int GetOverlayItemInsertionIndex(Point position)
  {
    for (var index = 0; index < _viewModel.OverlayItems.Count; index++)
    {
      if (OverlayItemsList.ItemContainerGenerator.ContainerFromIndex(index) is not ListBoxItem container)
      {
        continue;
      }

      var top = container.TranslatePoint(new Point(0, 0), OverlayItemsList).Y;

      if (position.Y < top + container.ActualHeight)
      {
        return position.Y < top + (container.ActualHeight / 2) ? index : index + 1;
      }
    }

    return _viewModel.OverlayItems.Count;
  }

  private static T? FindAncestor<T>(DependencyObject? source) where T : DependencyObject
  {
    var current = source;

    while (current is not null)
    {
      if (current is T match)
      {
        return match;
      }

      current = current is Visual
          ? VisualTreeHelper.GetParent(current)
          : LogicalTreeHelper.GetParent(current);
    }

    return null;
  }

  private void PreviewOverlay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
  {
    // Clicking an individual element in the live mockup (heading, label,
    // value, chart, bar) selects that element for editing. Clicking the
    // background/border still selects the matching global colour target.
    if (e.OriginalSource is not DependencyObject source)
    {
      return;
    }

    for (var current = source; current is not null; current = VisualTreeHelper.GetParent(current))
    {
      if (current is FrameworkElement element && element.Tag is string tag)
      {
        if (tag.StartsWith("el:", StringComparison.Ordinal) &&
            Enum.TryParse<OverlayElementRole>(tag[3..], ignoreCase: true, out var role) &&
            element.DataContext is OverlayItemViewModel owner)
        {
          _viewModel.SelectOverlayElement(owner.Id, role);
          e.Handled = true;
          return;
        }

        if (Enum.TryParse<OverlayColorTarget>(tag, out var target))
        {
          _viewModel.SelectColor(target);
          e.Handled = true;
          return;
        }
      }

      if (current is FrameworkElement { DataContext: OverlayItemViewModel item })
      {
        _viewModel.SelectedOverlayItem =
            _viewModel.OverlayItems.FirstOrDefault(option => option.Id == item.Id);
        break;
      }
    }
  }

  private void RefreshMonitors_Click(object sender, RoutedEventArgs e)
  {
    // The refresh itself never applies (its clear/repopulate would
    // otherwise persist a transient empty selection), but it raises a
    // Display apply when the selection had to be corrected because a
    // display vanished, so the unplugged monitor takes effect.
    _viewModel.RefreshMonitors();
  }

  private void ResetHotkey_Click(object sender, RoutedEventArgs e)
  {
    _viewModel.SetHotkey(HotkeyDefaults.Modifiers, HotkeyDefaults.VirtualKey);
  }

  private void ResetMonitorHotkey_Click(object sender, RoutedEventArgs e)
  {
    _viewModel.SetMonitorHotkey(HotkeyDefaults.MonitorSwitchModifiers, HotkeyDefaults.MonitorSwitchVirtualKey);
  }

  private void ResetPositionHotkey_Click(object sender, RoutedEventArgs e)
  {
    _viewModel.SetPositionHotkey(HotkeyDefaults.PositionSwitchModifiers, HotkeyDefaults.PositionSwitchVirtualKey);
  }

  private void HotkeyBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) =>
      ((TextBox)sender).SelectAll();

  private void HideOverlayFadeBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
  {
    // Only digits: fade times are non-negative numbers of milliseconds.
    e.Handled = e.Text.Length == 0 || e.Text.Any(c => c is < '0' or > '9');
  }

  private void HideOverlayFadeBox_Pasting(object sender, DataObjectPastingEventArgs e)
  {
    if (e.DataObject.GetDataPresent(DataFormats.Text) &&
        e.DataObject.GetData(DataFormats.Text) is string text &&
        text.Length > 0 &&
        text.All(c => c is >= '0' and <= '9') &&
        int.TryParse(text, out _))
    {
      return;
    }

    e.CancelCommand();
  }

  private void HotkeyBox_PreviewKeyDown(object sender, KeyEventArgs e) =>
      CaptureHotkey((TextBox)sender, e, _viewModel.SetHotkey);

  private void MonitorHotkeyBox_PreviewKeyDown(object sender, KeyEventArgs e) =>
      CaptureHotkey((TextBox)sender, e, _viewModel.SetMonitorHotkey);

  private void PositionHotkeyBox_PreviewKeyDown(object sender, KeyEventArgs e) =>
      CaptureHotkey((TextBox)sender, e, _viewModel.SetPositionHotkey);

  private void CaptureHotkey(TextBox box, KeyEventArgs e, Action<uint, uint> apply)
  {
    var key = e.Key == Key.System ? e.SystemKey : e.Key;

    // Tab and Shift+Tab leave the box so keyboard focus is not trapped.
    if (key == Key.Tab)
    {
      return;
    }

    // Escape leaves capture mode without registering a combination.
    if (key == Key.Escape)
    {
      e.Handled = true;
      Keyboard.ClearFocus();
      box.SelectionLength = 0;
      return;
    }

    e.Handled = true;

    if (IsModifierKey(key))
    {
      return;
    }

    var modifiers = Keyboard.Modifiers;
    uint nativeModifiers = 0;

    if ((modifiers & ModifierKeys.Control) != 0)
    {
      nativeModifiers |= NativeMethods.MOD_CONTROL;
    }

    if ((modifiers & ModifierKeys.Alt) != 0)
    {
      nativeModifiers |= NativeMethods.MOD_ALT;
    }

    if ((modifiers & ModifierKeys.Shift) != 0)
    {
      nativeModifiers |= NativeMethods.MOD_SHIFT;
    }

    if ((modifiers & ModifierKeys.Windows) != 0)
    {
      nativeModifiers |= NativeMethods.MOD_WIN;
    }

    if (nativeModifiers == 0)
    {
      _viewModel.ErrorMessage = "Include at least one modifier: Ctrl, Alt, Shift or Win.";
      return;
    }

    var virtualKey = KeyInterop.VirtualKeyFromKey(key);
    if (virtualKey == 0)
    {
      return;
    }

    var result = RunCaptureApply(apply, nativeModifiers, unchecked((uint)virtualKey));

    if (!result.IsSuccess)
    {
      // Registration failed and the previous binding was restored: keep
      // focus in the box so the user can immediately try another combo.
      // (A save warning still clears focus: the binding itself worked.)
      return;
    }

    // Drop focus and the select-all highlight once the new shortcut is captured.
    Keyboard.ClearFocus();
    box.SelectionLength = 0;
  }

  /// <summary>
  /// Runs one hotkey capture's apply and returns its own
  /// <see cref="SettingsApplyResult"/> (the outcome of the outermost
  /// apply raised synchronously by the capture); the failure revert's
  /// nested apply is ignored entirely.
  /// </summary>
  private SettingsApplyResult RunCaptureApply(Action<uint, uint> apply, uint modifiers, uint virtualKey)
  {
    _captureResult = null;
    apply(modifiers, virtualKey);
    return _captureResult ?? SettingsApplyResult.Success;
  }

  private static bool IsModifierKey(Key key) => key is
      Key.LeftCtrl or Key.RightCtrl or
      Key.LeftAlt or Key.RightAlt or
      Key.LeftShift or Key.RightShift or
      Key.LWin or Key.RWin or
      Key.None;
}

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
using SystemMonitor.ViewModels;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace SystemMonitor;

public partial class MainWindow : Window
{
  private readonly SettingsViewModel _viewModel;
  private bool _hiding;
  private bool _positioned;
  private bool _loading;
  private bool? _twoColumnLayout;

  private bool _initialSizeApplied;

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

  private enum ShellPage
  {
    Settings,
    Customize,
    About
  }

  private ShellPage _activePage = ShellPage.Settings;
  private int _navigationVersion;

  // Hotkey-capture plumbing: the outermost apply's outcome inside a
  // capture is what the capture box reacts to; the revert's nested apply
  // (always successful) must not overwrite it.
  private int _captureDepth;
  private SettingsApplyResult? _captureResult;

  public MainWindow(SettingsViewModel viewModel, ImageSource? icon)
  {
    InitializeComponent();

    FitToWorkArea();

    _viewModel = viewModel;
    DataContext = _viewModel;

    DataObject.AddPastingHandler(HideOverlayFadeAwayBox, HideOverlayFadeBox_Pasting);
    DataObject.AddPastingHandler(HideOverlayReappearDelayBox, HideOverlayFadeBox_Pasting);

    if (icon is not null)
    {
      Icon = icon;
    }

    // Live-apply through the view model's typed change event: each change
    // carries the area it affects, so the app runs only the relevant work.
    _viewModel.SettingsChanged += OnSettingsChanged;

    SizeChanged += OnSizeChanged;
    Loaded += OnLoadedForInitialSizing;
    UpdateCardLayout();
  }

  private void OnLoadedForInitialSizing(object sender, RoutedEventArgs e)
  {
    // Size the window on first open so the General card (the landing
    // content) is fully visible without scrolling; a scrollbar still
    // appears if content is taller than the chosen height.
    if (_initialSizeApplied)
    {
      return;
    }

    _initialSizeApplied = true;
    ApplyInitialGeneralHeight();
  }

  private void ApplyInitialGeneralHeight()
  {
    if (_activePage != ShellPage.Settings)
    {
      return;
    }

    var area = SystemParameters.WorkArea;
    if (area.Width <= 0 || area.Height <= 0)
    {
      return;
    }

    GeneralCard.UpdateLayout();
    var cardHeight = GeneralCard.ActualHeight;
    if (cardHeight <= 0)
    {
      return;
    }

    var footerHeight = FooterPanel.ActualHeight
        + FooterPanel.Margin.Top
        + FooterPanel.Margin.Bottom;
    var chromeHeight = SystemParameters.WindowCaptionHeight
        + (SystemParameters.ResizeFrameVerticalBorderWidth * 2)
        + 4;
    var needed = ContentHost.Margin.Top
        + cardHeight
        + GeneralCard.Margin.Bottom
        + CardsGrid.Margin.Bottom
        + footerHeight
        + chromeHeight;
    var maxHeight = Math.Max(MinHeight, area.Height);
    var target = Math.Clamp(Math.Ceiling(needed), MinHeight, maxHeight);

    if (Math.Abs(Height - target) > 1)
    {
      Height = target;

      if (_positioned)
      {
        Left = area.Left + Math.Max(0, (area.Width - Width) / 2);
        Top = area.Top + Math.Max(0, (area.Height - Height) / 2);
      }
    }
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

  private void OnSizeChanged(object sender, SizeChangedEventArgs e) => UpdateCardLayout();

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

    if (!_positioned)
    {
      var area = SystemParameters.WorkArea;
      Left = area.Left + Math.Max(0, (area.Width - Width) / 2);
      Top = area.Top + Math.Max(0, (area.Height - Height) / 2);
      _positioned = true;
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
    }), System.Windows.Threading.DispatcherPriority.Loaded);
  }

  public void UpdateSnapshot(SystemSnapshot snapshot) => _viewModel.UpdateSnapshot(snapshot);

  /// <summary>Aligns the overlay display dropdown with an external change, e.g. the switch-monitor hotkey.</summary>
  public void SyncMonitorSelection(AppSettings settings) => _viewModel.SyncMonitorSelection(settings);

  /// <summary>Aligns the overlay position dropdown with an external change, e.g. the switch-position hotkey.</summary>
  public void SyncPositionSelection(AppSettings settings) => _viewModel.SyncPositionSelection(settings);

  /// <summary>Updates the Custom position label after the overlay is dragged.</summary>
  public void SyncCustomPosition(int x, int y) => _viewModel.UpdateCustomPosition(x, y);

  /// <summary>Aligns the Start-with-Windows checkbox with a background apply result, without re-applying.</summary>
  public void SyncStartWithWindows(bool enabled) => _viewModel.SyncStartWithWindows(enabled);

  /// <summary>Disables the Start-with-Windows checkbox while its background update runs.</summary>
  public void SetStartWithWindowsBusy(bool busy) => _viewModel.IsApplyingStartupSetting = busy;

  /// <summary>Shows a non-fatal settings message (e.g. a failed background save) in the footer.</summary>
  public void ShowSettingsError(string? message) => _viewModel.ErrorMessage = message;

  /// <summary>
  /// Restores the whole view model from the app's live settings after a
  /// failed apply, without raising a settings change: no re-apply runs and
  /// nothing that never went live gets adopted or persisted.
  /// </summary>
  public void RestoreSettings(AppSettings settings) => _viewModel.RestoreFrom(settings);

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

  private SettingsApplyResult ApplySettingsImmediate(SettingsChangeArea area)
  {
    if (_loading || _viewModel.IsApplyingSuspended)
    {
      return SettingsApplyResult.Success;
    }

    var settings = _viewModel.ToSettings();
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
      var handle = new WindowInteropHelper(this).Handle;
      var enabled = 1;
      NativeMethods.DwmSetWindowAttribute(
          handle,
          NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE,
          ref enabled,
          sizeof(int));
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

  private void UpdateCardLayout()
  {
    // One long column by default; pair the cards into two columns when the
    // window is wide enough to give each card room beside the side menu,
    // such as when it is maximized.
    var useTwoColumns = WindowState == WindowState.Maximized || ActualWidth >= 1160;

    if (useTwoColumns != _twoColumnLayout)
    {
      _twoColumnLayout = useTwoColumns;

      if (useTwoColumns)
      {
        PlaceCard(GeneralCard, 0, 0, 1, new Thickness(0, 0, 8, 16));
        PlaceCard(OverlayCard, 0, 1, 1, new Thickness(8, 0, 0, 16));
        PlaceCard(StatusCard, 1, 0, 2, new Thickness(0, 0, 0, 16));
      }
      else
      {
        PlaceCard(GeneralCard, 0, 0, 2, new Thickness(0, 0, 0, 16));
        PlaceCard(OverlayCard, 1, 0, 2, new Thickness(0, 0, 0, 16));
        PlaceCard(StatusCard, 2, 0, 2, new Thickness(0, 0, 0, 16));
      }

      UpdateStatusLayout(useTwoColumns);
    }

    // The preview/editor split adapts continuously while the window resizes.
    UpdateCustomizeLayout();
    UpdateCustomizationLayout();
  }

  private void UpdateCustomizeLayout()
  {
    // Side by side once the card area can fit the real-size mockup and a
    // usable editor beside it; otherwise stack the two cards vertically.
    var available = CustomizeCards.ActualWidth > 0 && CustomizeCards.IsVisible
        ? CustomizeCards.ActualWidth
        : Math.Max(320, ActualWidth - 360);
    var sideBySide = available >= 780;

    if (sideBySide)
    {
      // Both columns size to content: the cards stay at their natural
      // (mockup / editor) size instead of expanding to fill the sector.
      CustomizePreviewColumn.Width = GridLength.Auto;
      CustomizeEditingColumn.Width = GridLength.Auto;
      CustomizePreviewRow.Height = GridLength.Auto;
      CustomizeEditingRow.Height = new GridLength(0);

      Grid.SetRow(PreviewCard, 0);
      Grid.SetColumn(PreviewCard, 0);
      Grid.SetColumnSpan(PreviewCard, 1);
      PreviewCard.Margin = new Thickness(0, 0, 8, 0);
      PreviewCard.HorizontalAlignment = HorizontalAlignment.Left;
      PreviewCard.VerticalAlignment = VerticalAlignment.Top;

      Grid.SetRow(EditingCard, 0);
      Grid.SetColumn(EditingCard, 1);
      Grid.SetColumnSpan(EditingCard, 1);
      EditingCard.Margin = new Thickness(8, 0, 0, 0);
      EditingCard.HorizontalAlignment = HorizontalAlignment.Left;
      EditingCard.VerticalAlignment = VerticalAlignment.Top;
    }
    else
    {
      CustomizePreviewColumn.Width = new GridLength(1, GridUnitType.Star);
      CustomizeEditingColumn.Width = new GridLength(0);
      CustomizePreviewRow.Height = GridLength.Auto;
      CustomizeEditingRow.Height = GridLength.Auto;

      Grid.SetRow(PreviewCard, 0);
      Grid.SetColumn(PreviewCard, 0);
      Grid.SetColumnSpan(PreviewCard, 2);
      PreviewCard.Margin = new Thickness(0, 0, 0, 8);
      PreviewCard.HorizontalAlignment = HorizontalAlignment.Left;
      PreviewCard.VerticalAlignment = VerticalAlignment.Top;

      Grid.SetRow(EditingCard, 1);
      Grid.SetColumn(EditingCard, 0);
      Grid.SetColumnSpan(EditingCard, 2);
      EditingCard.Margin = new Thickness(0);
      EditingCard.HorizontalAlignment = HorizontalAlignment.Left;
      EditingCard.VerticalAlignment = VerticalAlignment.Top;
    }
  }

  private void UpdateCustomizationLayout()
  {
    // Keep the Overlay items, Preview and Editing cards responsive: sit them
    // side by side when there is room, otherwise stack them vertically.
    var available = CustomizationCardsGrid.ActualWidth > 0 && CustomizationCardsGrid.IsVisible
        ? CustomizationCardsGrid.ActualWidth
        : Math.Max(320, ActualWidth - 260);
    var sideBySide = available >= 620;

    if (sideBySide)
    {
      CustomizationLeftColumn.Width = new GridLength(260);
      CustomizationRightColumn.Width = new GridLength(1, GridUnitType.Star);
      CustomizationRow0.Height = GridLength.Auto;
      CustomizationRow1.Height = new GridLength(0);

      Grid.SetRow(OverlayItemsCard, 0);
      Grid.SetColumn(OverlayItemsCard, 0);
      Grid.SetColumnSpan(OverlayItemsCard, 1);
      OverlayItemsCard.Margin = new Thickness(0, 0, 8, 0);
      OverlayItemsCard.VerticalAlignment = VerticalAlignment.Top;
      OverlayItemsCard.MaxHeight = double.PositiveInfinity;

      Grid.SetRow(CustomizeCards, 0);
      Grid.SetColumn(CustomizeCards, 1);
      Grid.SetColumnSpan(CustomizeCards, 1);
      CustomizeCards.Margin = new Thickness(8, 0, 0, 8);
      CustomizeCards.VerticalAlignment = VerticalAlignment.Top;
    }
    else
    {
      CustomizationLeftColumn.Width = new GridLength(1, GridUnitType.Star);
      CustomizationRightColumn.Width = new GridLength(0);
      CustomizationRow0.Height = GridLength.Auto;
      CustomizationRow1.Height = GridLength.Auto;

      Grid.SetRow(OverlayItemsCard, 0);
      Grid.SetColumn(OverlayItemsCard, 0);
      Grid.SetColumnSpan(OverlayItemsCard, 2);
      OverlayItemsCard.Margin = new Thickness(0, 0, 0, 8);
      OverlayItemsCard.VerticalAlignment = VerticalAlignment.Top;
      OverlayItemsCard.MaxHeight = double.PositiveInfinity;

      Grid.SetRow(CustomizeCards, 1);
      Grid.SetColumn(CustomizeCards, 0);
      Grid.SetColumnSpan(CustomizeCards, 2);
      CustomizeCards.Margin = new Thickness(0);
      CustomizeCards.VerticalAlignment = VerticalAlignment.Top;
    }

    // Cap the overlay items list height to the editing card so it scrolls
    // instead of growing taller than the biggest card.
    if (sideBySide && EditingCard.ActualHeight > 0)
    {
      OverlayItemsCard.MaxHeight = EditingCard.ActualHeight;
      OverlayItemsList.MaxHeight = Math.Max(60, EditingCard.ActualHeight - 70);
    }
    else
    {
      OverlayItemsCard.MaxHeight = double.PositiveInfinity;
      OverlayItemsList.MaxHeight = double.PositiveInfinity;
    }
  }

  private void CustomizeCards_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateCustomizeLayout();

  private void CustomizationCardsGrid_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateCustomizationLayout();

  private void EditingCard_SizeChanged(object sender, SizeChangedEventArgs e)
  {
    var sideBySide = !CustomizationRow1.Height.IsAuto;
    if (sideBySide && EditingCard.ActualHeight > 0)
    {
      OverlayItemsCard.MaxHeight = EditingCard.ActualHeight;
      OverlayItemsList.MaxHeight = Math.Max(60, EditingCard.ActualHeight - 70);
    }
  }

  private void Nav_Checked(object sender, RoutedEventArgs e)
  {
    if (!IsLoaded || ContentHost is null || sender is not RadioButton { Tag: string tag })
    {
      return;
    }

    var page = tag switch
    {
      "Customize" => ShellPage.Customize,
      "About" => ShellPage.About,
      _ => ShellPage.Settings
    };

    NavigateTo(page);
  }

  private FrameworkElement GetPage(ShellPage page) => page switch
  {
    ShellPage.Customize => CustomizePage,
    ShellPage.About => AboutPage,
    _ => SettingsPage
  };

  private static TranslateTransform EnsureTranslate(UIElement element)
  {
    if (element.RenderTransform is TranslateTransform existing)
    {
      return existing;
    }

    var transform = new TranslateTransform();
    element.RenderTransform = transform;
    return transform;
  }

  private void NavigateTo(ShellPage page)
  {
    if (page == _activePage)
    {
      return;
    }

    var version = ++_navigationVersion;
    var direction = page > _activePage ? 1 : -1;
    var outgoing = GetPage(_activePage);
    var incoming = GetPage(page);
    var pages = new[] { SettingsPage, CustomizePage, AboutPage };

    // Cancel any in-flight animations so rapid tab clicks never leave a
    // page half-visible or stuck off-screen.
    foreach (var candidate in pages)
    {
      candidate.BeginAnimation(OpacityProperty, null);
      EnsureTranslate(candidate).BeginAnimation(TranslateTransform.XProperty, null);
    }

    foreach (var candidate in pages)
    {
      if (!ReferenceEquals(candidate, outgoing) && !ReferenceEquals(candidate, incoming))
      {
        candidate.Visibility = Visibility.Collapsed;
        candidate.Opacity = 1;
        candidate.IsHitTestVisible = true;
        EnsureTranslate(candidate).X = 0;
      }
    }

    _activePage = page;

    if (outgoing.Visibility != Visibility.Visible)
    {
      outgoing.Visibility = Visibility.Collapsed;
      outgoing.Opacity = 1;
      EnsureTranslate(outgoing).X = 0;
      incoming.Visibility = Visibility.Visible;
      incoming.Opacity = 1;
      incoming.IsHitTestVisible = true;
      EnsureTranslate(incoming).X = 0;
      RefreshPageLayout(page);
      return;
    }

    var outgoingTransform = EnsureTranslate(outgoing);
    var incomingTransform = EnsureTranslate(incoming);

    outgoing.Visibility = Visibility.Visible;
    outgoing.Opacity = 1;
    outgoing.IsHitTestVisible = false;
    outgoingTransform.X = 0;

    incoming.Visibility = Visibility.Visible;
    incoming.Opacity = 0;
    incoming.IsHitTestVisible = false;
    incomingTransform.X = 36 * direction;

    var outDuration = TimeSpan.FromMilliseconds(130);
    var slideOut = new DoubleAnimation(0, -28 * direction, outDuration)
    {
      EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
    };
    var fadeOut = new DoubleAnimation(1, 0, outDuration)
    {
      EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
    };

    fadeOut.Completed += (_, _) =>
    {
      if (version != _navigationVersion)
      {
        return;
      }

      outgoing.Visibility = Visibility.Collapsed;
      outgoing.Opacity = 1;
      outgoing.IsHitTestVisible = true;
      outgoingTransform.X = 0;

      incoming.IsHitTestVisible = true;
      RefreshPageLayout(page);

      var inDuration = TimeSpan.FromMilliseconds(180);
      var fadeIn = new DoubleAnimation(0, 1, inDuration)
      {
        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
      };
      var slideIn = new DoubleAnimation(incomingTransform.X, 0, inDuration)
      {
        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
      };

      incoming.BeginAnimation(OpacityProperty, fadeIn);
      incomingTransform.BeginAnimation(TranslateTransform.XProperty, slideIn);
    };

    outgoingTransform.BeginAnimation(TranslateTransform.XProperty, slideOut);
    outgoing.BeginAnimation(OpacityProperty, fadeOut);
  }

  private void RefreshPageLayout(ShellPage page)
  {
    if (page == ShellPage.Customize)
    {
      // The Customize page becomes measurable only once visible, so let
      // its responsive layout pick the right arrangement now.
      UpdateCustomizeLayout();
      UpdateCustomizationLayout();
    }
    else if (page == ShellPage.Settings && !_initialSizeApplied)
    {
      // Layout pass for the default landing page.
      UpdateCardLayout();
    }
  }

  private void UpdateStatusLayout(bool useTwoColumns)
  {
    // The Status card is half width in the two-column layout, so stack its
    // panels there. A full-width card shows them side by side instead.
    if (useTwoColumns)
    {
      Grid.SetRow(StatusMetricsPanel, 0);
      Grid.SetColumn(StatusMetricsPanel, 0);
      Grid.SetColumnSpan(StatusMetricsPanel, 2);
      StatusMetricsPanel.Margin = new Thickness(0);

      Grid.SetRow(StatusSensorPanel, 1);
      Grid.SetColumn(StatusSensorPanel, 0);
      Grid.SetColumnSpan(StatusSensorPanel, 2);
      StatusSensorPanel.BorderThickness = new Thickness(0, 1, 0, 0);
      StatusSensorPanel.Padding = new Thickness(0, 14, 0, 0);
      StatusSensorPanel.Margin = new Thickness(0, 14, 0, 0);
    }
    else
    {
      Grid.SetRow(StatusMetricsPanel, 0);
      Grid.SetColumn(StatusMetricsPanel, 0);
      Grid.SetColumnSpan(StatusMetricsPanel, 1);
      StatusMetricsPanel.Margin = new Thickness(0, 0, 24, 0);

      Grid.SetRow(StatusSensorPanel, 0);
      Grid.SetColumn(StatusSensorPanel, 1);
      Grid.SetColumnSpan(StatusSensorPanel, 1);
      StatusSensorPanel.BorderThickness = new Thickness(1, 0, 0, 0);
      StatusSensorPanel.Padding = new Thickness(24, 0, 0, 0);
      StatusSensorPanel.Margin = new Thickness(0);
    }
  }

  private static void PlaceCard(
      FrameworkElement card,
      int row,
      int column,
      int columnSpan,
      Thickness margin)
  {
    Grid.SetRow(card, row);
    Grid.SetColumn(card, column);
    Grid.SetColumnSpan(card, columnSpan);
    card.Margin = margin;
  }

  protected override void OnStateChanged(EventArgs e)
  {
    base.OnStateChanged(e);

    if (WindowState == WindowState.Minimized)
    {
      HideToTray();
      return;
    }

    UpdateCardLayout();
  }

  protected override void OnClosed(EventArgs e)
  {
    // Detach from the long-lived view model so a closed window's handlers
    // cannot keep it (or fire applies) alive.
    _viewModel.SettingsChanged -= OnSettingsChanged;
    SizeChanged -= OnSizeChanged;
    Loaded -= OnLoadedForInitialSizing;

    base.OnClosed(e);
  }

  protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
  {
    if (AllowClose)
    {
      base.OnClosing(e);
      return;
    }

    e.Cancel = true;

    if (_viewModel.MinimizeOnClose)
    {
      HideToTray();
      return;
    }

    // Defer shutdown so the window finishes this closing pass first.
    Dispatcher.BeginInvoke(new Action(() => ExitRequested?.Invoke()));
  }

  private void Close_Click(object sender, RoutedEventArgs e) => Close();

  private void ResetAll_Click(object sender, RoutedEventArgs e)
  {
    var confirmed = MessageBox.Show(
        this,
        "Reset all settings to defaults?\n\nThis restores the overlay display, position, colours, hotkeys, and startup options, and cannot be undone.",
        "System Monitor",
        MessageBoxButton.YesNo,
        MessageBoxImage.Question);

    if (confirmed == MessageBoxResult.Yes)
    {
      _viewModel.ResetToDefaults();
    }
  }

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

  private void RestartElevated_Click(object sender, RoutedEventArgs e) =>
      RestartElevatedRequested?.Invoke();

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

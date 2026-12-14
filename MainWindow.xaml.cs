using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using SystemMonitor.Interop;
using SystemMonitor.Models;
using SystemMonitor.ViewModels;
using DrawingColor = System.Drawing.Color;
using Forms = System.Windows.Forms;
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
    UpdateCardLayout();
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

  private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
  {
    if (msg == NativeMethods.WM_GETMINMAXINFO)
    {
      ApplyMaximizedBounds(hwnd, lParam);
    }

    return IntPtr.Zero;
  }

  private static void ApplyMaximizedBounds(IntPtr hwnd, IntPtr lParam)
  {
    var monitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);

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

    var mmi = Marshal.PtrToStructure<NativeMethods.MINMAXINFO>(lParam);
    mmi.ptMaxPosition.X = info.rcWork.Left - info.rcMonitor.Left;
    mmi.ptMaxPosition.Y = info.rcWork.Top - info.rcMonitor.Top;
    mmi.ptMaxSize.X = info.rcWork.Right - info.rcWork.Left;
    mmi.ptMaxSize.Y = info.rcWork.Bottom - info.rcWork.Top;
    Marshal.StructureToPtr(mmi, lParam, true);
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
    // One long column by default; pair the cards into two rows when the
    // window is wide enough, such as when it is maximized.
    var useTwoColumns = WindowState == WindowState.Maximized || ActualWidth >= 980;

    if (useTwoColumns != _twoColumnLayout)
    {
      _twoColumnLayout = useTwoColumns;

      if (useTwoColumns)
      {
        PlaceCard(GeneralCard, 0, 0, 1, new Thickness(0, 0, 8, 16));
        PlaceCard(OverlayCard, 0, 1, 1, new Thickness(8, 0, 0, 16));
        PlaceCard(ColorsCard, 1, 0, 1, new Thickness(0, 0, 8, 16));
        PlaceCard(StatusCard, 1, 1, 1, new Thickness(8, 0, 0, 16));
      }
      else
      {
        PlaceCard(GeneralCard, 0, 0, 2, new Thickness(0, 0, 0, 16));
        PlaceCard(OverlayCard, 1, 0, 2, new Thickness(0, 0, 0, 16));
        PlaceCard(ColorsCard, 2, 0, 2, new Thickness(0, 0, 0, 16));
        PlaceCard(StatusCard, 3, 0, 2, new Thickness(0, 0, 0, 16));
      }

      // Only rework the inner layouts when the column threshold actually
      // flips (SizeChanged fires continuously while resizing).
      UpdateCustomizeLayout(useTwoColumns);
      UpdateStatusLayout(useTwoColumns);
    }
  }

  private void UpdateCustomizeLayout(bool useTwoColumns)
  {
    // The preview and editing panels live side by side in a single scaled row
    // that is anchored to the left edge, above the colour selection. The card
    // is half width in the two-column layout, so use the compact chip grid.
    Grid.SetRow(CustomizeSwatches, 1);
    Grid.SetRow(CustomizeGroups, 2);

    if (useTwoColumns)
    {
      CustomizeGroupsWide.Visibility = Visibility.Collapsed;
      CustomizeGroupsNarrow.Visibility = Visibility.Visible;
    }
    else
    {
      CustomizeGroupsWide.Visibility = Visibility.Visible;
      CustomizeGroupsNarrow.Visibility = Visibility.Collapsed;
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

  private void ColorHotspot_Click(object sender, MouseButtonEventArgs e)
  {
    if (sender is FrameworkElement { Tag: string tag } &&
        Enum.TryParse<OverlayColorTarget>(tag, out var target))
    {
      _viewModel.SelectColor(target);
      e.Handled = true;
    }
  }

  private void Swatch_Click(object sender, RoutedEventArgs e)
  {
    if (sender is FrameworkElement { Tag: string hex })
    {
      _viewModel.SetSelectedColor(hex);
    }
    else
    {
      // The rainbow swatch has no hex value; it opens the colour picker.
      OpenColorPicker();
    }
  }

  private void ColorChip_Click(object sender, RoutedEventArgs e)
  {
    if (sender is FrameworkElement { Tag: OverlayColorTarget target })
    {
      _viewModel.SelectColor(target);
    }
  }

  private void OpenColorPicker()
  {
    var option = _viewModel.SelectedColorOption;
    if (option is null)
    {
      return;
    }

    var current = option.Brush is SolidColorBrush brush
        ? brush.Color
        : Colors.White;

    using var dialog = new Forms.ColorDialog
    {
      FullOpen = true,
      AnyColor = true,
      Color = DrawingColor.FromArgb(current.R, current.G, current.B)
    };

    if (dialog.ShowDialog() == Forms.DialogResult.OK)
    {
      _viewModel.SetSelectedColor($"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}");
    }
  }

  private void ResetSelectedColor_Click(object sender, RoutedEventArgs e) => _viewModel.ResetSelectedColor();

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

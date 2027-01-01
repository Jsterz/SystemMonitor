using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using SystemMonitor.Models;
using SystemMonitor.Services;
using SystemMonitor.ViewModels;
using Application = System.Windows.Application;
using MessageBox = System.Windows.MessageBox;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;

namespace SystemMonitor;

public partial class App : Application
{
  // Preset overlay positions in Position-dropdown order. Custom is excluded:
  // it is a free-dragged spot, not a step in the cycle, so cycling from
  // Custom starts again at TopLeft.
  private static readonly OverlayCorner[] PresetOverlayCorners =
  {
    OverlayCorner.TopLeft,
    OverlayCorner.TopCenter,
    OverlayCorner.TopRight,
    OverlayCorner.MiddleLeft,
    OverlayCorner.Center,
    OverlayCorner.MiddleRight,
    OverlayCorner.BottomLeft,
    OverlayCorner.BottomCenter,
    OverlayCorner.BottomRight
  };

  private SingleInstanceService? _singleInstance;
  private ISettingsStore? _settingsService;
  private MonitorService? _monitor;
  private TrayIconService? _tray;
  private HotkeyService? _hotkey;
  private OverlayWindow? _overlay;
  private MainWindow? _main;
  private AppSettings? _settings;
  private ImageSource? _appIcon;
  private bool _isExiting;
  private bool _activationPending;
  private bool _reportingDispatcherError;
  private bool _isApplyingSettings;
  private DispatcherTimer? _persistTimer;
  private string? _loadNotice;
  private string? _hotkeyNotice;
  private SystemSnapshot? _lastSnapshot;
  private readonly SemaphoreSlim _startupGate = new(1, 1);
  private int _pendingStartupUpdates;

  protected override void OnStartup(StartupEventArgs e)
  {
    base.OnStartup(e);

    InstallGlobalExceptionHandlers();

    var replaceMode = e.Args.Any(arg =>
        string.Equals(arg, "--replace", StringComparison.OrdinalIgnoreCase));
    var startMinimizedArg = e.Args.Any(arg =>
        string.Equals(arg, "--minimized", StringComparison.OrdinalIgnoreCase));

    // Only ever one instance per session, whichever copy of the .exe was
    // launched. A second launch asks this instance to show its settings
    // window and exits without creating any window itself; a --minimized
    // launch (logon startup) stays silent instead of popping settings over
    // an already-running instance. The --replace launch used by the
    // elevated restart waits for this instance to shut down and takes over
    // the single-instance guard, so it is never dropped during the swap.
    _singleInstance = new SingleInstanceService(
        () => Dispatcher.BeginInvoke(ShowSettings));

    if (!_singleInstance.TryAcquirePrimary(
            replace: replaceMode,
            notifyExisting: !startMinimizedArg))
    {
      Shutdown();
      return;
    }

    try
    {
      _settingsService = new SettingsService();
      var loaded = _settingsService.Load();
      var firstRun = loaded.Status == SettingsLoadStatus.Missing;

      _loadNotice = loaded.Status switch
      {
        SettingsLoadStatus.Failed => string.IsNullOrWhiteSpace(loaded.Message)
            ? "The existing settings file could not be read and was not overwritten; defaults are in use for this session."
            : loaded.Message + " The existing file was not overwritten; defaults are in use for this session.",
        SettingsLoadStatus.CorruptRecovered => string.IsNullOrWhiteSpace(loaded.Message)
            ? "The settings file was corrupt and defaults were loaded."
            : loaded.Message,
        _ => null
      };

      _settings = loaded.Settings;

      // Apply the saved theme before any window is created so the first frame
      // uses the right palette and title-bar shade.
      ThemeManager.Apply(_settings.Theme);

      // Querying schtasks.exe must not block first paint; the result is
      // synced into the checkbox when it arrives (see
      // RefreshStartWithWindowsAsync).
      _ = RefreshStartWithWindowsAsync();

      _appIcon = IconFactory.CreateAppIcon();

      _monitor = new MonitorService();
      _monitor.SetDataMonitor(_settings.DataMonitorDeviceName);
      _monitor.SetUpdateInterval(_settings.UpdateIntervalMs);
      _monitor.SnapshotUpdated += OnSnapshotUpdated;

      _overlay = new OverlayWindow();
      _overlay.ApplySettings(_settings);
      _overlay.CustomPositionPreview += (x, y) => _main?.SyncCustomPosition(x, y);
      _overlay.CustomPositionChanged += OnOverlayCustomPositionChanged;

      var viewModel = new SettingsViewModel(_settings, _monitor.IsElevated);
      _main = new MainWindow(viewModel, _appIcon)
      {
        SaveRequested = ApplySettingsImmediate
      };
      MainWindow = _main;
      _main.SourceInitialized += (_, _) =>
      {
        if (_main is not null)
        {
          WindowTheme.ApplyTitleBar(_main);
        }
      };

      _main.RestartElevatedRequested += RestartElevated;
      _main.MinimizedToTray += () => _tray?.ShowMinimizeBalloon();
      _main.ExitRequested += ExitApplication;
      _main.HardwarePauseRequested += () => _monitor?.RefreshHardware(TimeSpan.FromMinutes(2));
      _main.HardwareRefreshRequested += () => _monitor?.RefreshHardware();

      _tray = new TrayIconService(Dispatcher);
      _tray.ShowSettingsRequested += ShowSettings;
      _tray.ToggleSettingsRequested += ToggleSettings;
      _tray.ToggleOverlayRequested += ToggleOverlay;
      _tray.ExitRequested += ExitApplication;
      _tray.SetOverlayVisible(_settings.ShowOverlayOnStart);

      _hotkey = new HotkeyService();
      _hotkey.Pressed += (_, id) =>
      {
        if (id == HotkeyService.ToggleOverlayId)
        {
          ToggleOverlay();
        }
        else if (id == HotkeyService.SwitchMonitorId)
        {
          SwitchOverlayMonitor();
        }
        else if (id == HotkeyService.SwitchPositionId)
        {
          SwitchOverlayPosition();
        }
      };

      var currentSettings = _settings;
      RegisterHotkeyWithFallback(
          HotkeyService.ToggleOverlayId,
          currentSettings.HotkeyModifiers,
          currentSettings.HotkeyVirtualKey,
          HotkeyDefaults.Modifiers,
          HotkeyDefaults.VirtualKey);

      RegisterHotkeyWithFallback(
          HotkeyService.SwitchMonitorId,
          currentSettings.MonitorHotkeyModifiers,
          currentSettings.MonitorHotkeyVirtualKey,
          HotkeyDefaults.MonitorSwitchModifiers,
          HotkeyDefaults.MonitorSwitchVirtualKey);

      RegisterHotkeyWithFallback(
          HotkeyService.SwitchPositionId,
          currentSettings.PositionHotkeyModifiers,
          currentSettings.PositionHotkeyVirtualKey,
          HotkeyDefaults.PositionSwitchModifiers,
          HotkeyDefaults.PositionSwitchVirtualKey);

      if (_main is not null)
      {
        UpdateNotice();
      }

      _monitor.Start();

      if (_settings.ShowOverlayOnStart)
      {
        ShowOverlay();
      }

      if (firstRun || (!startMinimizedArg && !_settings.StartMinimized))
      {
        ShowSettings();
      }

      // A second launch arrived while this instance was still starting and
      // asked for the settings window before the window existed.
      if (_activationPending)
      {
        ShowSettings();
      }
    }
    catch (Exception ex)
    {
      MessageBox.Show(
          "System Monitor could not start.\n\n" + ex.Message,
          "System Monitor",
          MessageBoxButton.OK,
          MessageBoxImage.Error);
      Shutdown();
    }
  }

  private void InstallGlobalExceptionHandlers()
  {
    DispatcherUnhandledException += OnDispatcherUnhandledException;
    TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
  }

  private void UninstallGlobalExceptionHandlers()
  {
    DispatcherUnhandledException -= OnDispatcherUnhandledException;
    TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
  }

  private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
  {
    // Keep the app running after a UI-thread failure instead of losing the
    // overlay and settings state to a crash; only the first failure at a
    // time is reported so a repeating fault does not stack messages. The
    // report is delivered silently into the settings window so no window is
    // created, shown, or activated and the user's foreground work and input
    // are never interrupted.
    e.Handled = true;

    if (_isExiting || _reportingDispatcherError)
    {
      return;
    }

    _reportingDispatcherError = true;

    try
    {
      var message =
          "System Monitor encountered an unexpected error and will try to keep running.\n\n" +
          e.Exception.Message;

      _main?.ShowSettingsError(message);
    }
    catch
    {
      // Reporting the failure is best-effort.
    }
    finally
    {
      _reportingDispatcherError = false;
    }
  }

  private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
  {
    e.SetObserved();
  }

  /// <summary>
  /// Registers a saved hotkey at startup, falling back to its default when
  /// the saved combination is taken. The fallback is for this session only:
  /// the saved settings are never rewritten, and the user is told through
  /// the settings notice.
  /// </summary>
  private void RegisterHotkeyWithFallback(
      int id,
      uint modifiers,
      uint virtualKey,
      uint fallbackModifiers,
      uint fallbackVirtualKey)
  {
    if (_hotkey!.TryRegister(id, modifiers, virtualKey, out _))
    {
      return;
    }

    var saved = HotkeyFormatter.Format(modifiers, virtualKey);

    if (_hotkey.TryRegister(id, fallbackModifiers, fallbackVirtualKey, out _))
    {
      var fallback = HotkeyFormatter.Format(fallbackModifiers, fallbackVirtualKey);
      AppendHotkeyNotice(
          $"The saved hotkey {saved} could not be registered. Using {fallback} for this session only; your saved settings were not changed.");
      return;
    }

    AppendHotkeyNotice($"The saved hotkey {saved} could not be registered.");
  }

  private void AppendHotkeyNotice(string message)
  {
    _hotkeyNotice = string.IsNullOrEmpty(_hotkeyNotice)
        ? message
        : _hotkeyNotice + "\n" + message;

    UpdateNotice();
  }

  private void UpdateNotice()
  {
    var notices = new List<string>();

    if (!string.IsNullOrWhiteSpace(_loadNotice))
    {
      notices.Add(_loadNotice!);
    }

    if (!string.IsNullOrWhiteSpace(_hotkeyNotice))
    {
      notices.Add(_hotkeyNotice!);
    }

    var combined = string.Join("\n", notices);
    _main?.ShowSettingsError(combined.Length == 0 ? null : combined);
  }

  private void ShowSettings()
  {
    if (_isExiting)
    {
      return;
    }

    if (_main is null || _settings is null)
    {
      // A second launch arrived while this instance was still starting.
      // Remember it so the settings window opens as soon as startup
      // finishes instead of the request being dropped.
      _activationPending = true;
      return;
    }

    _activationPending = false;
    PushLastSnapshot();
    _main.ShowSettings(_settings);
    UpdateNotice();
  }

  /// <summary>Double-clicking the tray icon shows the settings window, or hides it when already open.</summary>
  private void ToggleSettings()
  {
    if (_isExiting || _main is null || _settings is null)
    {
      return;
    }

    if (_main.IsVisible)
    {
      _main.HideToTray();
      return;
    }

    PushLastSnapshot();
    _main.ShowSettings(_settings);
    UpdateNotice();
  }

  /// <summary>
  /// Feeds the cached snapshot to the settings window so its Status card
  /// is current the moment it appears, instead of showing the last values
  /// from when it was hidden.
  /// </summary>
  private void PushLastSnapshot()
  {
    if (_lastSnapshot is not null && _main is not null)
    {
      _main.UpdateSnapshot(_lastSnapshot);
    }
  }

  private SettingsApplyResult ApplySettingsImmediate(AppSettings settings, SettingsChangeArea area)
  {
    // Re-entrancy guard: applying can sync the view model (e.g. the custom
    // position), whose notifications must not start a nested apply. The
    // outer apply already carries the latest snapshot.
    if (_isApplyingSettings)
    {
      return SettingsApplyResult.Success;
    }

    _isApplyingSettings = true;

    try
    {
      return ApplySettingsCore(settings, area);
    }
    finally
    {
      _isApplyingSettings = false;
    }
  }

  private SettingsApplyResult ApplySettingsCore(AppSettings settings, SettingsChangeArea area)
  {
    if (_hotkey is null || _settings is null || _settingsService is null || _overlay is null || _monitor is null)
    {
      return SettingsApplyResult.Failure("System Monitor is not ready yet.");
    }

    settings.Normalize();

    // Targeted apply: only the work for the areas that actually changed
    // runs, instead of the full pipeline on every UI edit.
    var applyHotkeys = area.HasFlag(SettingsChangeArea.Hotkeys);
    var applyDisplay = area.HasFlag(SettingsChangeArea.Display);
    var applyAppearance = area.HasFlag(SettingsChangeArea.Appearance);
    var applyStartup = area.HasFlag(SettingsChangeArea.Startup);
    var applyGeneral = area.HasFlag(SettingsChangeArea.General);

    // Register hotkeys before adopting the settings: on failure the
    // registration is rolled back to the previous combination and the
    // view model is restored below from the unchanged live snapshot, so
    // the UI keeps showing (and any later apply starts from) exactly
    // what is actually registered with Windows.
    var changedHotkeys = new List<(int Id, uint Modifiers, uint VirtualKey)>();

    if (applyHotkeys)
    {
      if (!TryRegisterChangedHotkey(
              HotkeyService.ToggleOverlayId,
              settings.HotkeyModifiers,
              settings.HotkeyVirtualKey,
              _settings.HotkeyModifiers,
              _settings.HotkeyVirtualKey,
              changedHotkeys,
              out var hotkeyError))
      {
        // The rejected snapshot was never adopted: bring the ENTIRE view
        // model back in line with the live settings — not just the
        // hotkeys — so a failed reset-to-defaults cannot leave reset
        // values visible (and persistable) while the overlay/monitor
        // still run the old behaviour.
        TryRestoreSettings();
        return SettingsApplyResult.Failure(hotkeyError ?? "The hotkey could not be registered.");
      }

      if (!TryRegisterChangedHotkey(
              HotkeyService.SwitchMonitorId,
              settings.MonitorHotkeyModifiers,
              settings.MonitorHotkeyVirtualKey,
              _settings.MonitorHotkeyModifiers,
              _settings.MonitorHotkeyVirtualKey,
              changedHotkeys,
              out var monitorHotkeyError))
      {
        TryRestoreSettings();
        return SettingsApplyResult.Failure(monitorHotkeyError ?? "The monitor hotkey could not be registered.");
      }

      if (!TryRegisterChangedHotkey(
              HotkeyService.SwitchPositionId,
              settings.PositionHotkeyModifiers,
              settings.PositionHotkeyVirtualKey,
              _settings.PositionHotkeyModifiers,
              _settings.PositionHotkeyVirtualKey,
              changedHotkeys,
              out var positionHotkeyError))
      {
        TryRestoreSettings();
        return SettingsApplyResult.Failure(positionHotkeyError ?? "The position hotkey could not be registered.");
      }
    }

    // Update the startup setting in the background if changed: spawning
    // schtasks.exe on the UI thread froze the window for seconds. The
    // queued update reverts the checkbox/settings if it fails.
    if (applyStartup && settings.StartWithWindows != _settings.StartWithWindows)
    {
      QueueStartupSettingChange(settings.StartWithWindows, _settings.StartWithWindows);
    }

    // The first time Custom is chosen, start from the overlay's current spot
    // instead of snapping it to the display origin.
    if (applyDisplay &&
        settings.OverlayCorner == OverlayCorner.Custom &&
        !settings.OverlayCustomPositionSet)
    {
      // No window handle yet (overlay never shown) means no current spot to
      // start from: leave the position unset instead of persisting a bogus
      // (0, 0) that would snap the overlay to the display origin.
      if (_overlay.TryGetCustomPosition(settings.MonitorDeviceName, out var customX, out var customY))
      {
        settings.OverlayCustomX = customX;
        settings.OverlayCustomY = customY;
        settings.OverlayCustomPositionSet = true;
        _main?.SyncCustomPosition(customX, customY);
      }
    }

    var hotkeysChanged = changedHotkeys.Count > 0;
    var showOverlayChanged = applyStartup && settings.ShowOverlayOnStart != _settings.ShowOverlayOnStart;
    var alwaysOnTopChanged = applyGeneral && settings.AlwaysOnTop != _settings.AlwaysOnTop;

    _settings = settings;

    // Hotkey changes persist immediately (the user just confirmed a new
    // binding; losing it to a crash inside the debounce window would be
    // confusing). Everything else applied live in memory above is written
    // by the coalescing timer, so a slider drag costs one file write.
    if (hotkeysChanged)
    {
      PersistSettings();
    }
    else
    {
      QueuePersistSettings();
    }

    if (applyDisplay)
    {
      _monitor.SetDataMonitor(_settings.DataMonitorDeviceName);
    }

    if (applyGeneral)
    {
      _monitor.SetUpdateInterval(_settings.UpdateIntervalMs);
    }

    if (applyAppearance)
    {
      ThemeManager.Apply(_settings.Theme);
    }

    if (showOverlayChanged)
    {
      if (_settings.ShowOverlayOnStart)
      {
        ShowOverlay();
      }
      else
      {
        HideOverlay();
      }
    }

    if (applyDisplay || applyAppearance || alwaysOnTopChanged)
    {
      _overlay.ApplyLiveSettings(_settings);
      _tray?.SetOverlayVisible(_overlay.IsVisible);
    }

    // The save outcome is reported by PersistSettings/QueuePersistSettings
    // through the dedicated save-status footer, not as an apply failure.
    return SettingsApplyResult.Success;
  }

  /// <summary>
  /// Best-effort failure-path restore of the view model from the live
  /// settings. Swallows exceptions: a throwing binding notification during
  /// the restore must never mask the original registration error, which
  /// still has to reach the settings window.
  /// </summary>
  private void TryRestoreSettings()
  {
    try
    {
      _main?.RestoreSettings(_settings!);
    }
    catch (Exception)
    {
      // Best effort only; the failure result below is what matters.
    }
  }

  /// <summary>
  /// Writes the current settings now and cancels any pending debounced
  /// write. Returns false when the write failed.
  /// </summary>
  private bool PersistSettings()
  {
    _persistTimer?.Stop();

    if (_settings is null || _settingsService is null)
    {
      return false;
    }

    var result = _settingsService.Save(_settings);

    if (result.IsSaved)
    {
      _loadNotice = null;

      if (!_isExiting)
      {
        _main?.ShowSaved();
        UpdateNotice();
      }
    }
    else if (!_isExiting)
    {
      _main?.ShowSaveFailed(result.Error);
    }

    return result.IsSaved;
  }

  private void QueuePersistSettings()
  {
    if (_settings is null)
    {
      return;
    }

    if (_persistTimer is null)
    {
      _persistTimer = new DispatcherTimer(DispatcherPriority.Background)
      {
        Interval = TimeSpan.FromMilliseconds(600)
      };
      _persistTimer.Tick += OnPersistTimerTick;
    }

    // Restarting the timer coalesces a burst of live edits (slider drags,
    // colour changes) into a single trailing write.
    _persistTimer.Stop();
    _persistTimer.Start();

    if (!_isExiting)
    {
      _main?.ShowSaving();
    }
  }

  private void OnPersistTimerTick(object? sender, EventArgs e)
  {
    _ = PersistSettings();
  }

  private async Task RefreshStartWithWindowsAsync()
  {
    try
    {
      var enabled = StartupManager.IsApplied();

      await Dispatcher.InvokeAsync(() =>
      {
        if (_isExiting || _settings is null)
        {
          return;
        }

        _settings.StartWithWindows = enabled;
        _main?.SyncStartWithWindows(enabled);
      });
    }
    catch (Exception)
    {
      // Keep the saved value when Windows cannot report the startup state.
    }
  }

  private void QueueStartupSettingChange(bool enabled, bool previousEnabled)
  {
    _pendingStartupUpdates++;
    _main?.SetStartWithWindowsBusy(true);
    _ = ApplyStartupSettingAsync(enabled, previousEnabled);
  }

  private async Task ApplyStartupSettingAsync(bool enabled, bool previousEnabled)
  {
    try
    {
      await _startupGate.WaitAsync().ConfigureAwait(false);

      try
      {
        StartupManager.Apply(enabled);
      }
      catch (Exception ex)
      {
        await Dispatcher.InvokeAsync(() =>
        {
          if (_isExiting)
          {
            return;
          }

          if (_settings is not null && _settings.StartWithWindows == enabled)
          {
            _settings.StartWithWindows = previousEnabled;
            PersistSettings();
          }

          _main?.SyncStartWithWindows(previousEnabled);
          _main?.ShowSettingsError("Could not update the Windows startup setting: " + ex.Message);
        });
      }
      finally
      {
        _startupGate.Release();
      }
    }
    finally
    {
      try
      {
        await Dispatcher.InvokeAsync(() =>
        {
          _pendingStartupUpdates--;

          if (_pendingStartupUpdates <= 0)
          {
            _pendingStartupUpdates = 0;
            _main?.SetStartWithWindowsBusy(false);
          }
        });
      }
      catch
      {
        // The dispatcher is shutting down with the app; nothing to update.
      }
    }
  }

  private bool TryRegisterChangedHotkey(
      int id,
      uint modifiers,
      uint virtualKey,
      uint previousModifiers,
      uint previousVirtualKey,
      List<(int Id, uint Modifiers, uint VirtualKey)> changedHotkeys,
      out string? error)
  {
    if (modifiers == previousModifiers && virtualKey == previousVirtualKey)
    {
      error = null;
      return true;
    }

    if (_hotkey!.TryRegister(id, modifiers, virtualKey, out error))
    {
      changedHotkeys.Add((id, previousModifiers, previousVirtualKey));
      return true;
    }

    // A later hotkey in the same apply failed: put the ones already
    // switched in this call back so Windows, settings, and the UI agree.
    RollbackChangedHotkeys(changedHotkeys);
    return false;
  }

  private void RollbackChangedHotkeys(List<(int Id, uint Modifiers, uint VirtualKey)> changedHotkeys)
  {
    for (var i = changedHotkeys.Count - 1; i >= 0; i--)
    {
      var (id, modifiers, virtualKey) = changedHotkeys[i];

      _hotkey!.TryRegister(id, modifiers, virtualKey, out _);
    }
  }

  private void OnOverlayCustomPositionChanged(int x, int y)
  {
    if (_settings is null || _settingsService is null)
    {
      return;
    }

    _settings.OverlayCorner = OverlayCorner.Custom;
    _settings.OverlayCustomX = x;
    _settings.OverlayCustomY = y;
    _settings.OverlayCustomPositionSet = true;

    PersistSettings();

    _main?.SyncCustomPosition(x, y);
    _overlay?.ApplySettings(_settings);
  }

  private void ToggleOverlay()
  {
    if (_isExiting || _overlay is null)
    {
      return;
    }

    if (_overlay.IsVisible)
    {
      HideOverlay();
    }
    else
    {
      ShowOverlay();
    }
  }

  private void HideOverlay()
  {
    if (_overlay is null)
    {
      return;
    }

    _overlay.Hide();
    _tray?.SetOverlayVisible(false);

    if (_settings is not null && _settings.ShowOverlayOnStart)
    {
      _settings.ShowOverlayOnStart = false;
      QueuePersistSettings();
    }

    _main?.SyncOverlayVisible(false);
  }

  private void SwitchOverlayMonitor()
  {
    if (_isExiting || _overlay is null || _settings is null || _settingsService is null)
    {
      return;
    }

    var screens = MonitorEnumerator.GetScreens().ToList();
    if (screens.Count < 2)
    {
      return;
    }

    var currentIndex = screens.FindIndex(s =>
        string.Equals(s.DeviceName, _settings.MonitorDeviceName, StringComparison.OrdinalIgnoreCase));

    // An empty setting means the overlay follows the primary display.
    if (currentIndex < 0)
    {
      currentIndex = screens.FindIndex(s => s.IsPrimary);
    }

    if (currentIndex < 0)
    {
      currentIndex = 0;
    }

    var next = screens[(currentIndex + 1) % screens.Count];

    _settings.MonitorDeviceName = next.DeviceName;

    PersistSettings();

    // ApplySettings lays out a visible overlay (forceLayout: true).
    _overlay.ApplySettings(_settings);

    _tray?.SetOverlayVisible(_overlay.IsVisible);
    _main?.SyncMonitorSelection(_settings);
  }

  private void SwitchOverlayPosition()
  {
    if (_isExiting || _overlay is null || _settings is null || _settingsService is null)
    {
      return;
    }

    // IndexOf is -1 for Custom, so (currentIndex + 1) lands on TopLeft;
    // BottomRight wraps back to TopLeft.
    var currentIndex = Array.IndexOf(PresetOverlayCorners, _settings.OverlayCorner);
    var next = PresetOverlayCorners[(currentIndex + 1) % PresetOverlayCorners.Length];

    _settings.OverlayCorner = next;

    PersistSettings();

    // ApplySettings lays out a visible overlay (forceLayout: true).
    _overlay.ApplySettings(_settings);

    _tray?.SetOverlayVisible(_overlay.IsVisible);
    _main?.SyncPositionSelection(_settings);
  }

  private void ShowOverlay()
  {
    if (_overlay is null || _settings is null)
    {
      return;
    }

    _overlay.ApplySettings(_settings);

    if (!_overlay.IsVisible)
    {
      _overlay.Show();
    }

    _overlay.ApplyLayout();
    _tray?.SetOverlayVisible(true);

    if (!_settings.ShowOverlayOnStart)
    {
      _settings.ShowOverlayOnStart = true;
      QueuePersistSettings();
    }

    _main?.SyncOverlayVisible(true);
  }



  private void OnSnapshotUpdated(object? sender, SystemSnapshot snapshot)
  {
    if (_isExiting)
    {
      return;
    }

    Dispatcher.BeginInvoke(() =>
    {
      if (_isExiting)
      {
        return;
      }

      _lastSnapshot = snapshot;
      _overlay?.UpdateSnapshot(snapshot);

      // A hidden settings window keeps its last values until shown again
      // (PushLastSnapshot feeds them on show); pushing them every tick
      // would churn the whole StatusCard binding stack for nothing.
      if (_main is not null && _main.IsVisible)
      {
        _main.UpdateSnapshot(snapshot);
      }

      _tray?.SetTooltip(BuildTooltip(snapshot));
    });
  }

  private static string BuildTooltip(SystemSnapshot snapshot)
  {
    var parts = new List<string>
    {
      $"CPU {snapshot.CpuUsagePercent:0}%"
      + (snapshot.CpuTempC.HasValue ? $" {snapshot.CpuTempC.Value:0}°C" : string.Empty)
    };

    if (snapshot.GpuUsagePercent.HasValue || snapshot.GpuTempC.HasValue)
    {
      var gpu = "GPU";

      if (snapshot.GpuUsagePercent.HasValue)
      {
        gpu += $" {snapshot.GpuUsagePercent.Value:0}%";
      }

      if (snapshot.GpuTempC.HasValue)
      {
        gpu += $" {snapshot.GpuTempC.Value:0}°C";
      }

      parts.Add(gpu);
    }

    parts.Add($"RAM {snapshot.RamUsagePercent:0}%");

    if (snapshot.FpsCurrent.HasValue)
    {
      parts.Add($"{snapshot.FpsCurrent.Value:0} FPS");
    }

    return "System Monitor · " + string.Join(" · ", parts);
  }

  private void RestartElevated()
  {
    try
    {
      var executable = Environment.ProcessPath;
      if (string.IsNullOrWhiteSpace(executable))
      {
        MessageBox.Show(
            "The application path could not be determined.",
            "System Monitor",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
        return;
      }

      Process.Start(new ProcessStartInfo
      {
        FileName = executable,
        UseShellExecute = true,
        Verb = "runas",
        Arguments = "--replace --minimized",
        WorkingDirectory = RuntimeFolder.DirectoryPath
      });

      ExitApplication();
    }
    catch (Win32Exception)
    {
      MessageBox.Show(
          "Elevation was cancelled. System Monitor is still running without administrator access.",
          "System Monitor",
          MessageBoxButton.OK,
          MessageBoxImage.Information);
    }
    catch (Exception ex)
    {
      MessageBox.Show(
          "Could not restart as administrator: " + ex.Message,
          "System Monitor",
          MessageBoxButton.OK,
          MessageBoxImage.Error);
    }
  }

  private void ExitApplication()
  {
    if (_isExiting)
    {
      return;
    }

    _isExiting = true;

    if (_main is not null)
    {
      _main.AllowClose = true;
    }

    Shutdown();
  }

  protected override void OnExit(ExitEventArgs e)
  {
    _isExiting = true;
    UninstallGlobalExceptionHandlers();

    // Flush any debounced live edits before shutting down.
    try
    {
      if (_persistTimer?.IsEnabled == true)
      {
        PersistSettings();
      }
    }
    catch (Exception)
    {
      // Best effort: shutdown continues regardless.
    }

    try
    {
      _monitor?.Dispose();
    }
    catch (Exception)
    {
      // Best effort: shutdown continues regardless.
    }

    try
    {
      _hotkey?.Dispose();
    }
    catch (Exception)
    {
      // Best effort: shutdown continues regardless.
    }

    try
    {
      _tray?.Dispose();
    }
    catch (Exception)
    {
      // Best effort: shutdown continues regardless.
    }

    try
    {
      if (_main is not null)
      {
        _main.AllowClose = true;
        _main.Close();
      }
    }
    catch
    {
      // Window may already be closed.
    }

    try
    {
      _overlay?.Close();
    }
    catch
    {
      // Window may already be closed.
    }

    // Disposed last, after the windows above: the listener stops and the
    // mutex is released only here, so a replacement instance taking over
    // never overlaps with this one still shutting down.
    try
    {
      _singleInstance?.Dispose();
    }
    catch (Exception)
    {
      // Best effort: shutdown continues regardless.
    }

    base.OnExit(e);
  }
}

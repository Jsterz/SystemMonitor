using System.ComponentModel;
using SystemMonitor.Models;
using SystemMonitor.ViewModels;
using Xunit;

namespace SystemMonitor.Tests;

public sealed class SettingsViewModelTests
{
  private static SettingsViewModel CreateViewModel(AppSettings? settings = null) =>
      new(settings ?? new AppSettings(), isElevated: false);

  [Fact]
  public void LoadFromToSettings_RoundTripsCoreValues()
  {
    var settings = new AppSettings
    {
      OverlayCorner = OverlayCorner.Custom,
      OverlayCustomX = 100,
      OverlayCustomY = 200,
      OverlayCustomPositionSet = true,
      OverlayOpacity = 0.75,
      OverlayScalePercent = 150,
      HideOverlayFadeAwayMs = 250,
      HideOverlayReappearDelayMs = 400,
      UpdateIntervalMs = 2000,
      StartWithWindows = true,
      StartMinimized = true,
      MinimizeOnClose = true,
      HotkeyModifiers = 1,
      HotkeyVirtualKey = 0x41
    };

    var roundTripped = CreateViewModel(settings).ToSettings();

    Assert.Equal(OverlayCorner.Custom, roundTripped.OverlayCorner);
    Assert.Equal(100, roundTripped.OverlayCustomX);
    Assert.Equal(200, roundTripped.OverlayCustomY);
    Assert.True(roundTripped.OverlayCustomPositionSet);
    Assert.Equal(0.75, roundTripped.OverlayOpacity);
    Assert.Equal(150, roundTripped.OverlayScalePercent);
    Assert.Equal(250, roundTripped.HideOverlayFadeAwayMs);
    Assert.Equal(400, roundTripped.HideOverlayReappearDelayMs);
    Assert.Equal(2000, roundTripped.UpdateIntervalMs);
    Assert.True(roundTripped.StartWithWindows);
    Assert.True(roundTripped.StartMinimized);
    Assert.True(roundTripped.MinimizeOnClose);
    Assert.Equal(1u, roundTripped.HotkeyModifiers);
    Assert.Equal(0x41u, roundTripped.HotkeyVirtualKey);
  }

  [Fact]
  public void ResetToDefaults_RaisesExactlyOneAllAreaChangeAndRestoresDefaults()
  {
    var settings = new AppSettings
    {
      OverlayCorner = OverlayCorner.BottomRight,
      OverlayCustomX = 12,
      OverlayCustomY = 34,
      OverlayCustomPositionSet = true,
      OverlayOpacity = 0.4,
      OverlayScalePercent = 250,
      HideOverlayFadeAwayMs = 900,
      HideOverlayReappearDelayMs = 1200,
      UpdateIntervalMs = 2000,
      ShowOverlayOnStart = false,
      HideOverlayOnHover = false,
      StartWithWindows = true,
      StartMinimized = true,
      MinimizeOnClose = true,
      HotkeyModifiers = 1,
      HotkeyVirtualKey = 0x41,
      MonitorHotkeyModifiers = 1,
      MonitorHotkeyVirtualKey = 0x42,
      PositionHotkeyModifiers = 1,
      PositionHotkeyVirtualKey = 0x43
    };
    settings.Colors.Background = "#11223344";
    settings.Colors.Accent = "#55667788";
    settings.Colors.Warm = "#12345678";

    var viewModel = CreateViewModel(settings);

    var areas = new List<SettingsChangeArea>();
    viewModel.SettingsChanged += areas.Add;

    viewModel.ResetToDefaults();

    Assert.Single(areas);
    Assert.Equal(SettingsChangeArea.All, areas[0]);

    var expected = new AppSettings();
    var actual = viewModel.ToSettings();

    Assert.Equal(expected.OverlayCorner, actual.OverlayCorner);
    Assert.Equal(-1, actual.OverlayCustomX);
    Assert.Equal(-1, actual.OverlayCustomY);
    Assert.False(actual.OverlayCustomPositionSet);
    Assert.Equal(expected.OverlayOpacity, actual.OverlayOpacity);
    Assert.Equal(expected.OverlayScalePercent, actual.OverlayScalePercent);
    Assert.Equal(expected.HideOverlayFadeAwayMs, actual.HideOverlayFadeAwayMs);
    Assert.Equal(expected.HideOverlayReappearDelayMs, actual.HideOverlayReappearDelayMs);
    Assert.Equal(expected.UpdateIntervalMs, actual.UpdateIntervalMs);
    Assert.Equal(expected.ShowOverlayOnStart, actual.ShowOverlayOnStart);
    Assert.Equal(expected.HideOverlayOnHover, actual.HideOverlayOnHover);
    Assert.Equal(expected.StartWithWindows, actual.StartWithWindows);
    Assert.Equal(expected.StartMinimized, actual.StartMinimized);
    Assert.Equal(expected.MinimizeOnClose, actual.MinimizeOnClose);
    Assert.Equal(expected.HotkeyModifiers, actual.HotkeyModifiers);
    Assert.Equal(expected.HotkeyVirtualKey, actual.HotkeyVirtualKey);
    Assert.Equal(expected.MonitorHotkeyModifiers, actual.MonitorHotkeyModifiers);
    Assert.Equal(expected.MonitorHotkeyVirtualKey, actual.MonitorHotkeyVirtualKey);
    Assert.Equal(expected.PositionHotkeyModifiers, actual.PositionHotkeyModifiers);
    Assert.Equal(expected.PositionHotkeyVirtualKey, actual.PositionHotkeyVirtualKey);
    Assert.Equal(new OverlayColors().Background, actual.Colors.Background);
    Assert.Equal(new OverlayColors().Accent, actual.Colors.Accent);
    Assert.Equal(new OverlayColors().Warm, actual.Colors.Warm);
  }

  [Fact]
  public void RestoreFrom_CopiesFieldsAndRaisesNoSettingsChanged()
  {
    var viewModel = CreateViewModel();
    viewModel.ScalePercent = 250;
    viewModel.UpdateIntervalMs = 3000;
    viewModel.SetHotkey(1, 0x41);
    viewModel.HideOverlayFadeAwayMs = 900;

    var areas = new List<SettingsChangeArea>();
    viewModel.SettingsChanged += areas.Add;

    var restore = new AppSettings
    {
      OverlayCorner = OverlayCorner.Center,
      OverlayScalePercent = 150,
      UpdateIntervalMs = 2000,
      HotkeyModifiers = 3,
      HotkeyVirtualKey = 0x42,
      HideOverlayFadeAwayMs = 250
    };

    viewModel.RestoreFrom(restore);

    // Pure state restore: no apply may be triggered from it, or a failed
    // apply would re-enter the apply path and adopt rejected values.
    Assert.Empty(areas);

    var roundTripped = viewModel.ToSettings();
    Assert.Equal(OverlayCorner.Center, roundTripped.OverlayCorner);
    Assert.Equal(150, roundTripped.OverlayScalePercent);
    Assert.Equal(2000, roundTripped.UpdateIntervalMs);
    Assert.Equal(3u, roundTripped.HotkeyModifiers);
    Assert.Equal(0x42u, roundTripped.HotkeyVirtualKey);
    Assert.Equal(250, roundTripped.HideOverlayFadeAwayMs);
  }

  [Fact]
  public void UpdateIntervalOptions_IncludeNonPresetCurrentValue()
  {
    var viewModel = CreateViewModel();
    viewModel.UpdateIntervalMs = 1500;

    var current = Assert.Single(viewModel.UpdateIntervalOptions, o => o.Milliseconds == 1500);
    Assert.Equal("1.5 s", current.Label);
    Assert.Equal(6, viewModel.UpdateIntervalOptions.Count);

    viewModel.UpdateIntervalMs = 1000;

    Assert.Equal(5, viewModel.UpdateIntervalOptions.Count);
    Assert.DoesNotContain(viewModel.UpdateIntervalOptions, o => o.Milliseconds == 1500);
  }

  [Fact]
  public void RefreshMonitors_ReconcilesNullSelectionAgainstRequestedDevice()
  {
    var viewModel = CreateViewModel();
    Assert.NotNull(viewModel.SelectedMonitor);

    var requested = viewModel.SelectedMonitor!.DeviceName;
    viewModel.SelectedMonitor = null;

    // The async cold-start fill sees a null selection; it must reconcile
    // against the requested device name, not silently pick the primary.
    viewModel.RefreshMonitors();

    Assert.NotNull(viewModel.SelectedMonitor);
    Assert.Equal(requested, viewModel.SelectedMonitor!.DeviceName);
  }

  [Fact]
  public void UpdateIntervalMs_ClampsToSupportedRange()
  {
    var viewModel = CreateViewModel();

    viewModel.UpdateIntervalMs = 100;
    Assert.Equal(500, viewModel.UpdateIntervalMs);

    viewModel.UpdateIntervalMs = 99999;
    Assert.Equal(5000, viewModel.UpdateIntervalMs);

    viewModel.UpdateIntervalMs = 1500;
    Assert.Equal(1500, viewModel.UpdateIntervalMs);
  }

  [Fact]
  public void UpdateIntervalMs_RaisesGeneralAreaOnChange()
  {
    var viewModel = CreateViewModel();

    var areas = new List<SettingsChangeArea>();
    viewModel.SettingsChanged += areas.Add;

    viewModel.UpdateIntervalMs = 3000;

    Assert.Single(areas);
    Assert.Equal(SettingsChangeArea.General, areas[0]);
  }

  [Fact]
  public void LoadFrom_UnsetCustomPositionKeepsInCollectionSelectionWithPlainLabel()
  {
    var settings = new AppSettings
    {
      OverlayCorner = OverlayCorner.Custom,
      OverlayCustomX = -1,
      OverlayCustomY = -1,
      OverlayCustomPositionSet = false
    };

    var viewModel = CreateViewModel(settings);

    var custom = Assert.Single(viewModel.Corners, c => c.Value == OverlayCorner.Custom);
    Assert.Same(custom, viewModel.SelectedCorner);
    Assert.Equal("Custom", custom.Label);
  }

  [Fact]
  public void UpdateCustomPosition_UpdatesPersistentInstanceLabelInPlace()
  {
    var viewModel = CreateViewModel();

    var custom = viewModel.Corners.Single(c => c.Value == OverlayCorner.Custom);
    var raised = new List<string?>();
    custom.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

    viewModel.UpdateCustomPosition(30, 40);

    Assert.Equal("Custom (30, 40)", custom.Label);
    Assert.Contains(nameof(CornerOption.Label), raised);

    // One persistent instance: the collection entry never churns during
    // a drag, and the selection stays valid.
    Assert.Same(custom, viewModel.Corners.Single(c => c.Value == OverlayCorner.Custom));
    Assert.Same(custom, viewModel.SelectedCorner);
    Assert.True(viewModel.ToSettings().OverlayCustomPositionSet);
    Assert.Equal(30, viewModel.ToSettings().OverlayCustomX);
    Assert.Equal(40, viewModel.ToSettings().OverlayCustomY);
  }

  [Fact]
  public void HideOverlayFadeDurations_ClampToSaneUpperBound()
  {
    var viewModel = CreateViewModel();

    viewModel.HideOverlayFadeAwayMs = 999999999;
    Assert.Equal(60000, viewModel.HideOverlayFadeAwayMs);

    viewModel.HideOverlayReappearDelayMs = 999999999;
    Assert.Equal(60000, viewModel.HideOverlayReappearDelayMs);

    viewModel.HideOverlayFadeAwayMs = 0;
    Assert.Equal(0, viewModel.HideOverlayFadeAwayMs);
  }
}

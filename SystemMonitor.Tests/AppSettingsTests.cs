using SystemMonitor.Models;
using Xunit;

namespace SystemMonitor.Tests;

public sealed class AppSettingsTests
{
  [Fact]
  public void Normalize_ClampsOutOfRangeValues()
  {
    var settings = new AppSettings
    {
      OverlayOpacity = 2.5,
      OverlayScalePercent = 1000,
      HideOverlayFadeAwayMs = -50,
      HideOverlayReappearDelayMs = -1
    };

    settings.Normalize();

    Assert.Equal(1.0, settings.OverlayOpacity);
    Assert.Equal(300, settings.OverlayScalePercent);
    Assert.Equal(0, settings.HideOverlayFadeAwayMs);
    Assert.Equal(0, settings.HideOverlayReappearDelayMs);
  }

  [Fact]
  public void Normalize_RestoresZeroHotkeysToDefaults()
  {
    var settings = new AppSettings
    {
      HotkeyModifiers = 0,
      HotkeyVirtualKey = 0,
      MonitorHotkeyModifiers = 0,
      MonitorHotkeyVirtualKey = 0,
      PositionHotkeyModifiers = 0,
      PositionHotkeyVirtualKey = 0
    };

    settings.Normalize();

    Assert.Equal(HotkeyDefaults.Modifiers, settings.HotkeyModifiers);
    Assert.Equal(HotkeyDefaults.VirtualKey, settings.HotkeyVirtualKey);
    Assert.Equal(HotkeyDefaults.MonitorSwitchModifiers, settings.MonitorHotkeyModifiers);
    Assert.Equal(HotkeyDefaults.MonitorSwitchVirtualKey, settings.MonitorHotkeyVirtualKey);
    Assert.Equal(HotkeyDefaults.PositionSwitchModifiers, settings.PositionHotkeyModifiers);
    Assert.Equal(HotkeyDefaults.PositionSwitchVirtualKey, settings.PositionHotkeyVirtualKey);
  }

  [Fact]
  public void Normalize_KeepsValidHotkeysAndCreatesColors()
  {
    var settings = new AppSettings
    {
      HotkeyModifiers = 1,
      HotkeyVirtualKey = 65,
      Colors = null!
    };

    settings.Normalize();

    Assert.Equal(1u, settings.HotkeyModifiers);
    Assert.Equal(65u, settings.HotkeyVirtualKey);
    Assert.NotNull(settings.Colors);
  }

  [Fact]
  public void Clone_DeepCopiesColors()
  {
    var settings = new AppSettings();
    settings.Colors.Accent = "#112233";

    var clone = settings.Clone();
    clone.Colors.Accent = "#445566";

    Assert.Equal("#112233", settings.Colors.Accent);
  }

  [Fact]
  public void Normalize_MigratesOldSentinelFilesToExplicitFlag()
  {
    // Settings written before OverlayCustomPositionSet existed used
    // non-negative coordinates to mean "position chosen".
    var settings = new AppSettings
    {
      OverlayCustomX = 123,
      OverlayCustomY = 456,
      OverlayCustomPositionSet = false
    };

    settings.Normalize();

    Assert.True(settings.OverlayCustomPositionSet);
    Assert.Equal(123, settings.OverlayCustomX);
    Assert.Equal(456, settings.OverlayCustomY);
  }

  [Fact]
  public void Normalize_LeavesCustomPositionUnsetWithNegativeSentinel()
  {
    var settings = new AppSettings
    {
      OverlayCustomX = -1,
      OverlayCustomY = -1,
      OverlayCustomPositionSet = false
    };

    settings.Normalize();

    Assert.False(settings.OverlayCustomPositionSet);
    Assert.Equal(-1, settings.OverlayCustomX);
    Assert.Equal(-1, settings.OverlayCustomY);
  }

  [Fact]
  public void Normalize_KeepsNegativeCustomCoordinatesOnceFlagIsSet()
  {
    // A monitor placed left of/above the primary yields legitimately
    // negative offsets that must survive normalization.
    var settings = new AppSettings
    {
      OverlayCustomX = -30,
      OverlayCustomY = -40,
      OverlayCustomPositionSet = true
    };

    settings.Normalize();

    Assert.True(settings.OverlayCustomPositionSet);
    Assert.Equal(-30, settings.OverlayCustomX);
    Assert.Equal(-40, settings.OverlayCustomY);
  }

  [Fact]
  public void Normalize_StripsInvalidHotkeyModifierBits()
  {
    // 0x8000/0x4000 are not registerable modifier bits (MOD_NOREPEAT and
    // beyond); the valid Ctrl+Shift core must survive.
    var settings = new AppSettings
    {
      HotkeyModifiers = 0x0006 | 0xC000,
      HotkeyVirtualKey = 65
    };

    settings.Normalize();

    Assert.Equal(0x0006u, settings.HotkeyModifiers);
    Assert.Equal(65u, settings.HotkeyVirtualKey);
  }

  [Fact]
  public void Normalize_ResetsHotkeyWithoutAnyModifierToDefaults()
  {
    // Every bit was junk: nothing registerable remains.
    var settings = new AppSettings
    {
      HotkeyModifiers = 0xC000,
      HotkeyVirtualKey = 65
    };

    settings.Normalize();

    Assert.Equal(HotkeyDefaults.Modifiers, settings.HotkeyModifiers);
    Assert.Equal(HotkeyDefaults.VirtualKey, settings.HotkeyVirtualKey);
  }

  [Fact]
  public void Normalize_ResetsLaterHotkeyWhenCombinationsCollide()
  {
    // Monitor repeats the toggle combination, so the later binding in
    // cycle order is reset; toggle and the distinct position stay.
    var settings = new AppSettings
    {
      HotkeyModifiers = 3,
      HotkeyVirtualKey = 0x41,
      MonitorHotkeyModifiers = 3,
      MonitorHotkeyVirtualKey = 0x41,
      PositionHotkeyModifiers = 3,
      PositionHotkeyVirtualKey = 0x42
    };

    settings.Normalize();

    Assert.Equal(3u, settings.HotkeyModifiers);
    Assert.Equal(0x41u, settings.HotkeyVirtualKey);
    Assert.Equal(HotkeyDefaults.MonitorSwitchModifiers, settings.MonitorHotkeyModifiers);
    Assert.Equal(HotkeyDefaults.MonitorSwitchVirtualKey, settings.MonitorHotkeyVirtualKey);
    Assert.Equal(3u, settings.PositionHotkeyModifiers);
    Assert.Equal(0x42u, settings.PositionHotkeyVirtualKey);
  }

  [Fact]
  public void Normalize_ResetsPositionHotkeyWhenItDuplicatesAnotherBinding()
  {
    var settings = new AppSettings
    {
      HotkeyModifiers = 3,
      HotkeyVirtualKey = 0x41,
      MonitorHotkeyModifiers = 5,
      MonitorHotkeyVirtualKey = 0x42,
      PositionHotkeyModifiers = 5,
      PositionHotkeyVirtualKey = 0x42
    };

    settings.Normalize();

    Assert.Equal(3u, settings.HotkeyModifiers);
    Assert.Equal(0x41u, settings.HotkeyVirtualKey);
    Assert.Equal(5u, settings.MonitorHotkeyModifiers);
    Assert.Equal(0x42u, settings.MonitorHotkeyVirtualKey);
    Assert.Equal(HotkeyDefaults.PositionSwitchModifiers, settings.PositionHotkeyModifiers);
    Assert.Equal(HotkeyDefaults.PositionSwitchVirtualKey, settings.PositionHotkeyVirtualKey);
  }

  [Fact]
  public void Normalize_SkipsCollidingDefaultWhenRehomingDuplicate()
  {
    // Toggle was moved onto the monitor binding's factory default
    // (Ctrl+Shift+2), so re-homing the colliding monitor binding to its
    // own default would keep the duplicate: it takes the next free
    // default in the fixed cycle (Ctrl+Shift+3) instead.
    var settings = new AppSettings
    {
      HotkeyModifiers = HotkeyDefaults.MonitorSwitchModifiers,
      HotkeyVirtualKey = HotkeyDefaults.MonitorSwitchVirtualKey,
      MonitorHotkeyModifiers = HotkeyDefaults.MonitorSwitchModifiers,
      MonitorHotkeyVirtualKey = HotkeyDefaults.MonitorSwitchVirtualKey,
      PositionHotkeyModifiers = 3,
      PositionHotkeyVirtualKey = 0x41
    };

    settings.Normalize();

    Assert.Equal(HotkeyDefaults.MonitorSwitchModifiers, settings.HotkeyModifiers);
    Assert.Equal(HotkeyDefaults.MonitorSwitchVirtualKey, settings.HotkeyVirtualKey);
    Assert.Equal(HotkeyDefaults.PositionSwitchModifiers, settings.MonitorHotkeyModifiers);
    Assert.Equal(HotkeyDefaults.PositionSwitchVirtualKey, settings.MonitorHotkeyVirtualKey);
    Assert.Equal(3u, settings.PositionHotkeyModifiers);
    Assert.Equal(0x41u, settings.PositionHotkeyVirtualKey);
  }

  [Fact]
  public void Normalize_GivesCollidingThirdBindingTheRemainingDefault()
  {
    // Toggle and monitor already hold two of the three factory defaults,
    // so the colliding position binding gets the only remaining one.
    var settings = new AppSettings
    {
      HotkeyModifiers = HotkeyDefaults.Modifiers,
      HotkeyVirtualKey = HotkeyDefaults.VirtualKey,
      MonitorHotkeyModifiers = HotkeyDefaults.MonitorSwitchModifiers,
      MonitorHotkeyVirtualKey = HotkeyDefaults.MonitorSwitchVirtualKey,
      PositionHotkeyModifiers = HotkeyDefaults.Modifiers,
      PositionHotkeyVirtualKey = HotkeyDefaults.VirtualKey
    };

    settings.Normalize();

    Assert.Equal(HotkeyDefaults.Modifiers, settings.HotkeyModifiers);
    Assert.Equal(HotkeyDefaults.VirtualKey, settings.HotkeyVirtualKey);
    Assert.Equal(HotkeyDefaults.MonitorSwitchModifiers, settings.MonitorHotkeyModifiers);
    Assert.Equal(HotkeyDefaults.MonitorSwitchVirtualKey, settings.MonitorHotkeyVirtualKey);
    Assert.Equal(HotkeyDefaults.PositionSwitchModifiers, settings.PositionHotkeyModifiers);
    Assert.Equal(HotkeyDefaults.PositionSwitchVirtualKey, settings.PositionHotkeyVirtualKey);
  }

  [Fact]
  public void Normalize_ResetsOutOfRangeOverlayCorner()
  {
    var settings = new AppSettings
    {
      OverlayCorner = (OverlayCorner)99
    };

    settings.Normalize();

    Assert.Equal(OverlayCorner.TopLeft, settings.OverlayCorner);
  }

  [Fact]
  public void Normalize_ClampsUpdateInterval()
  {
    var tooFast = new AppSettings { UpdateIntervalMs = 400 };
    tooFast.Normalize();
    Assert.Equal(500, tooFast.UpdateIntervalMs);

    var tooSlow = new AppSettings { UpdateIntervalMs = 99999 };
    tooSlow.Normalize();
    Assert.Equal(5000, tooSlow.UpdateIntervalMs);

    var inRange = new AppSettings { UpdateIntervalMs = 1500 };
    inRange.Normalize();
    Assert.Equal(1500, inRange.UpdateIntervalMs);
  }
}

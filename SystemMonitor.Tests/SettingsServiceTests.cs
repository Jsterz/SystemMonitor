using System;
using System.IO;
using SystemMonitor.Models;
using SystemMonitor.Services;
using Xunit;

namespace SystemMonitor.Tests;

public sealed class SettingsServiceTests : IDisposable
{
  private readonly string _directory =
      Path.Combine(Path.GetTempPath(), "SystemMonitorTests", Guid.NewGuid().ToString("N"));
  private readonly string _path;

  public SettingsServiceTests()
  {
    _path = Path.Combine(_directory, "settings.json");
  }

  public void Dispose()
  {
    try
    {
      Directory.Delete(_directory, recursive: true);
    }
    catch
    {
      // Best-effort temp cleanup.
    }
  }

  [Fact]
  public void SaveLoad_RoundTripsSettings()
  {
    var service = new SettingsService(_path);
    Assert.False(service.Exists);

    var settings = new AppSettings
    {
      MonitorDeviceName = @"\\.\DISPLAY2",
      OverlayCorner = OverlayCorner.BottomRight,
      OverlayCustomX = 123,
      OverlayCustomY = 456,
      OverlayOpacity = 0.75,
      OverlayScalePercent = 150
    };
    settings.Colors.Accent = "#11223344";

    Assert.True(service.Save(settings));
    Assert.True(service.Exists);

    var loaded = new SettingsService(_path).Load();

    Assert.Equal(settings.MonitorDeviceName, loaded.MonitorDeviceName);
    Assert.Equal(settings.OverlayCorner, loaded.OverlayCorner);
    Assert.Equal(123, loaded.OverlayCustomX);
    Assert.Equal(456, loaded.OverlayCustomY);
    Assert.Equal(0.75, loaded.OverlayOpacity);
    Assert.Equal(150, loaded.OverlayScalePercent);
    Assert.Equal("#11223344", loaded.Colors.Accent);
  }

  [Fact]
  public void DefaultSettingsPath_IsNextToTheExecutable()
  {
    // The portable setup file must be discoverable next to the .exe the
    // user launched, not buried in %LOCALAPPDATA%.
    var processPath = Environment.ProcessPath;
    var expectedDirectory = !string.IsNullOrWhiteSpace(processPath) &&
        !string.Equals(
            Path.GetFileNameWithoutExtension(processPath),
            "dotnet",
            StringComparison.OrdinalIgnoreCase)
        ? Path.GetDirectoryName(processPath)
        : AppContext.BaseDirectory;

    Assert.Equal("SystemMonitor.json", Path.GetFileName(SettingsService.DefaultSettingsPath));
    Assert.Equal(expectedDirectory, Path.GetDirectoryName(SettingsService.DefaultSettingsPath));
  }

  [Fact]
  public void Load_MissingFileReturnsDefaults()
  {
    var loaded = new SettingsService(_path).Load();

    Assert.Equal(OverlayCorner.TopLeft, loaded.OverlayCorner);
    Assert.Equal(1.0, loaded.OverlayOpacity);
  }

  [Fact]
  public void SaveLoad_RoundTripsCustomPositionFlagWithNegativeCoordinates()
  {
    var service = new SettingsService(_path);

    var settings = new AppSettings
    {
      OverlayCorner = OverlayCorner.Custom,
      OverlayCustomX = -30,
      OverlayCustomY = -40,
      OverlayCustomPositionSet = true
    };

    Assert.True(service.Save(settings));

    var loaded = new SettingsService(_path).Load();

    Assert.True(loaded.OverlayCustomPositionSet);
    Assert.Equal(-30, loaded.OverlayCustomX);
    Assert.Equal(-40, loaded.OverlayCustomY);
    Assert.Equal(OverlayCorner.Custom, loaded.OverlayCorner);
  }

  [Fact]
  public void Load_CorruptFileReturnsDefaultsAndKeepsBackup()
  {
    Directory.CreateDirectory(_directory);
    var garbage = "{ this is not valid json !!";
    File.WriteAllText(_path, garbage);

    var loaded = new SettingsService(_path).Load();

    Assert.Equal(OverlayCorner.TopLeft, loaded.OverlayCorner);
    Assert.Equal(1.0, loaded.OverlayOpacity);

    var backups = Directory.GetFiles(_directory, "settings.json.corrupt-*.bak");
    Assert.Single(backups);
    Assert.Equal(garbage, File.ReadAllText(backups[0]));
  }

  [Fact]
  public void Load_CorruptFileTwiceKeepsBothDistinctBackups()
  {
    Directory.CreateDirectory(_directory);
    var garbage = "{ corrupt";

    File.WriteAllText(_path, garbage);
    _ = new SettingsService(_path).Load();

    File.WriteAllText(_path, garbage);
    _ = new SettingsService(_path).Load();

    var backups = Directory.GetFiles(_directory, "settings.json.corrupt-*.bak");

    Assert.Equal(2, backups.Length);
    Assert.NotEqual(backups[0], backups[1]);
    Assert.All(backups, path => Assert.Equal(garbage, File.ReadAllText(path)));
  }

  [Fact]
  public void Load_NullCornerKeepsRemainingSettings()
  {
    Directory.CreateDirectory(_directory);
    File.WriteAllText(_path,
        """
        {
          "MonitorDeviceName": "TestDisplay",
          "OverlayCorner": null,
          "OverlayOpacity": 0.5
        }
        """);

    var loaded = new SettingsService(_path).Load();

    Assert.Equal(OverlayCorner.TopLeft, loaded.OverlayCorner);
    Assert.Equal("TestDisplay", loaded.MonitorDeviceName);
    Assert.Equal(0.5, loaded.OverlayOpacity);
  }

  [Fact]
  public void Load_MixedCaseCornerNameLoadsCorrectly()
  {
    Directory.CreateDirectory(_directory);
    File.WriteAllText(_path, """{ "OverlayCorner": "topright" }""");

    var loaded = new SettingsService(_path).Load();

    Assert.Equal(OverlayCorner.TopRight, loaded.OverlayCorner);
  }

  [Fact]
  public void Load_NumericCornerValueLoadsCorrectly()
  {
    Directory.CreateDirectory(_directory);
    File.WriteAllText(_path, """{ "OverlayCorner": 2 }""");

    var loaded = new SettingsService(_path).Load();

    Assert.Equal(OverlayCorner.TopRight, loaded.OverlayCorner);
  }

  [Fact]
  public void Load_InvalidNumericCornerFallsBackToDefault()
  {
    Directory.CreateDirectory(_directory);
    File.WriteAllText(_path,
        """
        {
          "MonitorDeviceName": "TestDisplay",
          "OverlayCorner": 99
        }
        """);

    var loaded = new SettingsService(_path).Load();

    Assert.Equal(OverlayCorner.TopLeft, loaded.OverlayCorner);
    Assert.Equal("TestDisplay", loaded.MonitorDeviceName);
  }

  [Fact]
  public void Load_UnknownCornerStringKeepsRemainingSettings()
  {
    Directory.CreateDirectory(_directory);
    File.WriteAllText(_path,
        """
        {
          "MonitorDeviceName": "TestDisplay",
          "OverlayCorner": "Diagonal",
          "OverlayOpacity": 0.5,
          "OverlayScalePercent": 200
        }
        """);

    var loaded = new SettingsService(_path).Load();

    Assert.Equal(OverlayCorner.TopLeft, loaded.OverlayCorner);
    Assert.Equal("TestDisplay", loaded.MonitorDeviceName);
    Assert.Equal(0.5, loaded.OverlayOpacity);
    Assert.Equal(200, loaded.OverlayScalePercent);
  }
}

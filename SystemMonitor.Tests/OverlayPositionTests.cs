using System.Drawing;
using SystemMonitor;
using SystemMonitor.Models;
using Xunit;

namespace SystemMonitor.Tests;

public sealed class OverlayPositionTests
{
  private static readonly Rectangle Bounds = new(0, 0, 1920, 1080);

  private static (int X, int Y) At(OverlayCorner corner, int customX = -1, int customY = -1) =>
      OverlayWindow.ComputePosition(Bounds, width: 330, height: 196, margin: 20, corner, customX, customY);

  [Theory]
  [InlineData(OverlayCorner.TopLeft, 20, 20)]
  [InlineData(OverlayCorner.TopCenter, 795, 20)]
  [InlineData(OverlayCorner.TopRight, 1570, 20)]
  [InlineData(OverlayCorner.MiddleLeft, 20, 442)]
  [InlineData(OverlayCorner.Center, 795, 442)]
  [InlineData(OverlayCorner.MiddleRight, 1570, 442)]
  [InlineData(OverlayCorner.BottomLeft, 20, 864)]
  [InlineData(OverlayCorner.BottomCenter, 795, 864)]
  [InlineData(OverlayCorner.BottomRight, 1570, 864)]
  public void PresetCorners(OverlayCorner corner, int expectedX, int expectedY)
  {
    var (x, y) = At(corner);

    Assert.Equal(expectedX, x);
    Assert.Equal(expectedY, y);
  }

  [Fact]
  public void CustomUsesOffsetsRelativeToBounds()
  {
    var offsetBounds = new Rectangle(1920, 0, 1920, 1080);

    var (x, y) = OverlayWindow.ComputePosition(
        offsetBounds, 330, 196, 20, OverlayCorner.Custom, 200, 150);

    Assert.Equal(2120, x);
    Assert.Equal(150, y);
  }

  [Fact]
  public void CustomNegativeClampsToOrigin()
  {
    var (x, y) = At(OverlayCorner.Custom, -50, -50);

    Assert.Equal(0, x);
    Assert.Equal(0, y);
  }

  [Theory]
  // Physical size is resolution-relative only: a 330px-wide design rendered
  // on a 4K screen is 660 device pixels regardless of the DPI scaling, so
  // the window (sized in device pixels by SetWindowPos) always exactly
  // fits the RenderTransform-scaled content (sized in DIPs) — at 150% the
  // content is 440 DIPs and the window is 660 device pixels = 440 DIPs.
  [InlineData(3840, 2160, 1.0, 660)]
  [InlineData(3840, 2160, 1.25, 660)]
  [InlineData(3840, 2160, 1.5, 660)]
  [InlineData(3840, 2160, 2.0, 660)]
  [InlineData(1920, 1080, 1.0, 330)]
  [InlineData(1920, 1080, 1.5, 330)]
  [InlineData(2560, 1440, 1.25, 440)]
  public void ScaledLayoutPhysicalWidthIsResolutionRelativeOnly(
      int screenWidth, int screenHeight, double dpiScale, int expectedWidth)
  {
    var bounds = new Rectangle(0, 0, screenWidth, screenHeight);

    var layout = OverlayWindow.ComputeScaledLayout(
        desiredWidth: 330, desiredHeight: 196, bounds, dpiScale, dpiScale, scalePercent: 100);

    Assert.Equal(expectedWidth, layout.Width);
    // The window's DIP width (device pixels / DPI) must equal the
    // RenderTransform-scaled content width, or the content is clipped.
    Assert.Equal(330 * layout.ContentScale, layout.Width / dpiScale, precision: 6);
  }

  [Fact]
  public void ScaledLayout1080pAt100PercentIsUnscaled()
  {
    var layout = OverlayWindow.ComputeScaledLayout(
        330, 196, Bounds, dpiScaleX: 1.0, dpiScaleY: 1.0, scalePercent: 100);

    Assert.Equal(1.0, layout.ContentScale);
    Assert.Equal(330, layout.Width);
    Assert.Equal(196, layout.Height);
    Assert.Equal(20, layout.Margin);
  }

  [Fact]
  public void ScaledLayout4KAt150PercentScalesContentNotWindowDips()
  {
    var bounds = new Rectangle(0, 0, 3840, 2160);

    var layout = OverlayWindow.ComputeScaledLayout(
        330, 196, bounds, dpiScaleX: 1.5, dpiScaleY: 1.5, scalePercent: 100);

    // 2 / 1.5: content renders 440x261 DIPs into a 660x392 device-pixel
    // window — fitting exactly, where WPF's preserved 330-DIP window
    // would clip the right ~25%.
    Assert.Equal(2.0 / 1.5, layout.ContentScale, precision: 10);
    Assert.Equal(660, layout.Width);
    Assert.Equal(392, layout.Height);
    Assert.Equal(40, layout.Margin);
  }

  [Fact]
  public void ScaledLayoutUserScaleAppliesOnTopOfResolutionScale()
  {
    var bounds = new Rectangle(0, 0, 3840, 2160);

    var layout = OverlayWindow.ComputeScaledLayout(
        330, 196, bounds, dpiScaleX: 1.5, dpiScaleY: 1.5, scalePercent: 150);

    Assert.Equal(990, layout.Width);
    Assert.Equal(60, layout.Margin);
  }

  [Fact]
  public void OversizedOverlayClampsIntoBounds()
  {
    var (x, y) = OverlayWindow.ComputePosition(
        Bounds, width: 4000, height: 2000, margin: 20, OverlayCorner.BottomRight, -1, -1);

    Assert.Equal(0, x);
    Assert.Equal(0, y);
  }
}

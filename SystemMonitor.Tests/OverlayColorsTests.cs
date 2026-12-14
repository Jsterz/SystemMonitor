using SystemMonitor.Models;
using Xunit;

namespace SystemMonitor.Tests;

public sealed class OverlayColorsTests
{
  [Theory]
  [InlineData("#FFFFFF", "#FFFFFF")]
  [InlineData("ffffff", "#FFFFFF")]
  [InlineData("#80FF0000", "#80FF0000")]
  [InlineData("#FFFF0000", "#FF0000")]
  public void TryNormalizeHex_AcceptsValidForms(string input, string expected)
  {
    Assert.True(OverlayColors.TryNormalizeHex(input, out var normalized));
    Assert.Equal(expected, normalized);
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("#FFF")]
  [InlineData("#GGGGGG")]
  [InlineData("#12345")]
  public void TryNormalizeHex_RejectsInvalidForms(string? input)
  {
    Assert.False(OverlayColors.TryNormalizeHex(input, out _));
  }

  [Fact]
  public void CreateBrush_FreezesAndUsesAlpha()
  {
    var brush = OverlayColors.CreateBrush("#80FF0000");

    Assert.True(brush.IsFrozen);
    Assert.Equal(0x80, brush.Color.A);
    Assert.Equal(0xFF, brush.Color.R);
  }

  [Fact]
  public void CreateBrush_InvalidHexFallsBackToWhite()
  {
    var brush = OverlayColors.CreateBrush("not-a-color");

    Assert.Equal(255, brush.Color.R);
    Assert.Equal(255, brush.Color.G);
    Assert.Equal(255, brush.Color.B);
  }

  [Fact]
  public void Normalize_ReplacesInvalidWithDefaults()
  {
    var colors = new OverlayColors { Background = "bogus", Hot = "#123456" };

    colors.Normalize();

    Assert.Equal(OverlayColors.DefaultBackground, colors.Background);
    Assert.Equal("#123456", colors.Hot);
  }

  [Fact]
  public void GetSet_RoundTripsEveryTarget()
  {
    var colors = new OverlayColors();

    foreach (var target in Enum.GetValues<OverlayColorTarget>())
    {
      colors.Set(target, "#01020304");
      Assert.Equal("#01020304", colors.Get(target));
    }
  }

  [Fact]
  public void Clone_IsIndependentAndEqual()
  {
    var colors = new OverlayColors { Accent = "#112233" };

    var clone = colors.Clone();
    clone.Accent = "#445566";

    Assert.Equal("#112233", colors.Accent);
    Assert.NotEqual(colors, clone);
    Assert.Equal(colors, colors.Clone());
  }
}

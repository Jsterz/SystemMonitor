using SystemMonitor.Services;
using Xunit;
using FpsMonitor = SystemMonitor.Services.FpsMonitor;

namespace SystemMonitor.Tests;

public sealed class FpsMathTests
{
  private static FpsMonitor.PresentSample[] Every10Ms(int count, long startTick = 0)
  {
    var samples = new FpsMonitor.PresentSample[count];
    for (var i = 0; i < count; i++)
    {
      samples[i] = new FpsMonitor.PresentSample(i * 10.0, startTick + i * 10L);
    }

    return samples;
  }

  [Fact]
  public void ComputeFps_CurrentWindow()
  {
    // 201 samples at 10 ms intervals spanning 2 s; the trailing 1 s
    // window holds 101 samples over 1000 ms -> 100 fps.
    var samples = Every10Ms(201);

    var fps = FpsMonitor.ComputeFps(samples, nowTick: 2000, seconds: 1.0);

    Assert.Equal(100.0, fps);
  }

  [Fact]
  public void ComputeFps_TooFewSamplesReturnsNull()
  {
    var samples = Every10Ms(1);

    Assert.Null(FpsMonitor.ComputeFps(samples, nowTick: 0, seconds: 1.0));
  }

  [Fact]
  public void ComputeFps_OlderSamplesExcluded()
  {
    // Samples 10000..11000 tick; now=11000, 1 s window covers the second
    // half only.
    var samples = Every10Ms(201, startTick: 10000);

    var fps = FpsMonitor.ComputeFps(samples, nowTick: 11000 + 1000, seconds: 1.0);

    Assert.Equal(100.0, fps);
  }

  [Fact]
  public void ComputeOnePercentLow_WorstFramesDominate()
  {
    // 199 intervals: 198 x 10 ms then one 100 ms hitch. The worst 1%
    // (2 frames) averages (100 + 10) / 2 = 55 ms -> ~18.18 fps.
    var times = new List<double> { 0 };
    for (var i = 0; i < 198; i++)
    {
      times.Add(times[^1] + 10);
    }

    times.Add(times[^1] + 100);

    var samples = times
        .Select((time, index) => new FpsMonitor.PresentSample(time, index * 10L))
        .ToArray();

    var low = FpsMonitor.ComputeOnePercentLow(samples, nowTick: 2000, seconds: 60.0);

    Assert.NotNull(low);
    Assert.Equal(1000.0 / 55.0, low.Value, precision: 6);
  }

  [Fact]
  public void ComputeOnePercentLow_TooFewFramesReturnsNull()
  {
    var samples = Every10Ms(50);

    Assert.Null(FpsMonitor.ComputeOnePercentLow(samples, nowTick: 500, seconds: 60.0));
  }
}

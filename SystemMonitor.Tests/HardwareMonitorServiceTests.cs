using SystemMonitor.Models;
using SystemMonitor.Services;
using Xunit;

namespace SystemMonitor.Tests;

public sealed class HardwareMonitorServiceTests
{
  [Fact]
  public void OrderWithDisplayedFirst_PutsDisplayedGpuBeforeDetectionOrder()
  {
    var integrated = new GpuStats("AMD Radeon(TM) Graphics", true, 12, 48, 1800, 512, 2048, null);
    var discrete = new GpuStats("NVIDIA GeForce RTX 5070 Ti", false, 58, 54, 2640, 8420, 16303, 1420);

    var ordered = HardwareMonitorService.OrderWithDisplayedFirst(
        new[] { integrated, discrete },
        discrete);

    Assert.Same(discrete, ordered[0]);
    Assert.Same(integrated, ordered[1]);
  }

  [Fact]
  public void OrderWithDisplayedFirst_LeavesOrderWhenDisplayedIsMissing()
  {
    var first = new GpuStats("GPU A", false, 1, 30, 1000, 0, 0, null);
    var second = new GpuStats("GPU B", false, 2, 31, 1000, 0, 0, null);

    var ordered = HardwareMonitorService.OrderWithDisplayedFirst(
        new[] { first, second },
        displayed: null);

    Assert.Equal(new[] { first, second }, ordered);
  }
}

using SystemMonitor.ViewModels;
using Xunit;

namespace SystemMonitor.Tests;

public sealed class ModelNameTests
{
  [Theory]
  [InlineData("AMD Ryzen 7 9800X3D", "9800X3D")]
  [InlineData("AMD Ryzen 9 9950X", "9950X")]
  [InlineData("Intel Core i9-14900K", "i9-14900K")]
  [InlineData("Intel(R) Core(TM) i7-13700K", "i7-13700K")]
  [InlineData("AMD Ryzen Threadripper PRO 7975WX", "7975WX")]
  [InlineData(null, "--")]
  [InlineData("", "--")]
  public void ShortenCpuModel(string? name, string expected) =>
      Assert.Equal(expected, OverlayViewModel.ShortenCpuModel(name));

  [Theory]
  [InlineData("NVIDIA GeForce RTX 5070 Ti", "RTX5070Ti")]
  [InlineData("AMD Radeon RX 7900 XTX", "RX7900XTX")]
  [InlineData("Intel UHD Graphics 770", "UHD770")]
  [InlineData("Intel(R) Graphics", "iGPU")]
  [InlineData("AMD Radeon(TM) Graphics", "iGPU")]
  [InlineData(null, "--")]
  public void ShortenGpuModel(string? name, string expected) =>
      Assert.Equal(expected, OverlayViewModel.ShortenGpuModel(name));
}

using System.Globalization;
using System.Windows;
using System.Windows.Data;
using SystemMonitor.ViewModels;
using Xunit;

namespace SystemMonitor.Tests;

public sealed class InverseBoolConverterTests
{
  private static readonly InverseBoolConverter Converter = new();

  [Fact]
  public void Convert_InvertsBooleanValues()
  {
    Assert.Equal(false, Converter.Convert(true, typeof(bool), null!, CultureInfo.InvariantCulture));
    Assert.Equal(true, Converter.Convert(false, typeof(bool), null!, CultureInfo.InvariantCulture));
  }

  [Fact]
  public void Convert_NonBoolInputReturnsDoNothing()
  {
    // Binding init pushes UnsetValue/null before the real value arrives;
    // DoNothing leaves the target's default instead of disabling it.
    Assert.Same(Binding.DoNothing, Converter.Convert(null!, typeof(bool), null!, CultureInfo.InvariantCulture));
    Assert.Same(Binding.DoNothing, Converter.Convert(DependencyProperty.UnsetValue, typeof(bool), null!, CultureInfo.InvariantCulture));
    Assert.Same(Binding.DoNothing, Converter.Convert("yes", typeof(bool), null!, CultureInfo.InvariantCulture));
  }

  [Fact]
  public void ConvertBack_IsNotSupported()
  {
    Assert.Throws<NotSupportedException>(
        () => Converter.ConvertBack(false, typeof(bool), null!, CultureInfo.InvariantCulture));
  }
}

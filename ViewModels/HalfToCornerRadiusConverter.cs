using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace SystemMonitor.ViewModels;

/// <summary>
/// Turns a bar height into a pill corner radius (half the height), so a
/// thicker overlay bar keeps rounded ends.
/// </summary>
public sealed class HalfToCornerRadiusConverter : IValueConverter
{
  public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
  {
    var half = value is double height && height > 0 ? height / 2 : 3;
    return new CornerRadius(half);
  }

  public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
      throw new NotSupportedException();
}

using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace SystemMonitor.ViewModels;

/// <summary>Boolean negation for one-way bindings such as IsEnabled on a busy flag.</summary>
public sealed class InverseBoolConverter : IValueConverter
{
  public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
      value is bool boolean ? !boolean : Binding.DoNothing;

  public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
      throw new NotSupportedException("InverseBoolConverter is one-way only.");
}

using System.Globalization;
using System.Management;

namespace SystemMonitor.Services;

/// <summary>
/// Fallback CPU temperature source via the ACPI thermal zone WMI provider.
/// </summary>
internal static class CpuTemperatureReader
{
  internal static double? ConvertTenthsKelvinToCelsius(double raw)
  {
    var celsius = raw / 10.0 - 273.15;
    return celsius >= 1 && celsius <= 150 ? celsius : null;
  }

  public static double? TryReadCelsius()
  {
    try
    {
      using var searcher = new ManagementObjectSearcher(
          @"root\WMI",
          "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature");
      using var results = searcher.Get();

      double? highest = null;

      foreach (ManagementBaseObject item in results)
      {
        using var zone = item;
        var raw = zone["CurrentTemperature"];
        if (raw is null)
        {
          continue;
        }

        double value;
        try
        {
          value = Convert.ToDouble(raw, CultureInfo.InvariantCulture);
        }
        catch (Exception)
        {
          continue;
        }

        if (ConvertTenthsKelvinToCelsius(value) is { } celsius &&
            (highest is null || celsius > highest.Value))
        {
          highest = celsius;
        }
      }

      return highest;
    }
    catch (Exception)
    {
      return null;
    }
  }
}

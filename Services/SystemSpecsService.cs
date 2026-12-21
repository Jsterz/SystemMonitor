using System.Globalization;
using System.Management;
using Microsoft.Win32;

namespace SystemMonitor.Services;

public sealed record SystemSpecs(
    string OsName,
    string SystemModel,
    string BaseBoard,
    string BiosVersion);

/// <summary>
/// Static PC identity (OS, system model, motherboard, BIOS) for the PC specs
/// card. Read once and cached: these values do not change while the app runs.
/// </summary>
public static class SystemSpecsService
{
  private static readonly object Gate = new();
  private static SystemSpecs? _cached;

  public static SystemSpecs Read()
  {
    lock (Gate)
    {
      return _cached ??= Load();
    }
  }

  private static SystemSpecs Load()
  {
    return new SystemSpecs(
        ReadOsName(),
        ReadSystemModel(),
        ReadBaseBoard(),
        ReadBiosVersion());
  }

  private static string ReadOsName()
  {
    try
    {
      using var key = Registry.LocalMachine.OpenSubKey(
          @"SOFTWARE\Microsoft\Windows NT\CurrentVersion",
          writable: false);
      if (key is null)
      {
        return "--";
      }

      var productName = (key.GetValue("ProductName") as string)?.Trim() ?? string.Empty;
      var buildText = key.GetValue("CurrentBuildNumber") as string;
      var ubr = key.GetValue("UBR");

      if (!int.TryParse(buildText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var build))
      {
        build = 0;
      }

      // Windows 11 still reports "Windows 10 ..." in ProductName on some
      // builds; the build number is the reliable signal.
      if (build >= 22000 && productName.StartsWith("Windows 10", StringComparison.OrdinalIgnoreCase))
      {
        productName = "Windows 11" + productName["Windows 10".Length..];
      }

      if (string.IsNullOrWhiteSpace(productName))
      {
        productName = "Windows";
      }

      if (build <= 0)
      {
        return productName;
      }

      var result = $"{productName}  ·  Build {build.ToString(CultureInfo.InvariantCulture)}";
      if (ubr is not null &&
          int.TryParse(Convert.ToString(ubr, CultureInfo.InvariantCulture), NumberStyles.Integer,
              CultureInfo.InvariantCulture, out var updateBuild) &&
          updateBuild > 0)
      {
        result += "." + updateBuild.ToString(CultureInfo.InvariantCulture);
      }

      return result;
    }
    catch
    {
      return "--";
    }
  }

  private static string ReadSystemModel()
  {
    try
    {
      using var searcher = new ManagementObjectSearcher(
          "SELECT Manufacturer, Model FROM Win32_ComputerSystem");
      using var results = searcher.Get();

      foreach (ManagementObject item in results)
      {
        using (item)
        {
          var manufacturer = GetString(item, "Manufacturer");
          var model = GetString(item, "Model");
          return Combine(manufacturer, model);
        }
      }
    }
    catch
    {
      // Fall through to the placeholder.
    }

    return "--";
  }

  private static string ReadBaseBoard()
  {
    try
    {
      using var searcher = new ManagementObjectSearcher(
          "SELECT Manufacturer, Product FROM Win32_BaseBoard");
      using var results = searcher.Get();

      foreach (ManagementObject item in results)
      {
        using (item)
        {
          var manufacturer = GetString(item, "Manufacturer");
          var product = GetString(item, "Product");
          return Combine(manufacturer, product);
        }
      }
    }
    catch
    {
      // Fall through to the placeholder.
    }

    return "--";
  }

  private static string ReadBiosVersion()
  {
    try
    {
      using var searcher = new ManagementObjectSearcher(
          "SELECT Manufacturer, SMBIOSBIOSVersion FROM Win32_BIOS");
      using var results = searcher.Get();

      foreach (ManagementObject item in results)
      {
        using (item)
        {
          var manufacturer = GetString(item, "Manufacturer");
          var version = GetString(item, "SMBIOSBIOSVersion");
          if (string.IsNullOrWhiteSpace(version))
          {
            return "--";
          }

          if (string.IsNullOrWhiteSpace(manufacturer) ||
              version.StartsWith(manufacturer, StringComparison.OrdinalIgnoreCase))
          {
            return version;
          }

          return $"{manufacturer} {version}";
        }
      }
    }
    catch
    {
      // Fall through to the placeholder.
    }

    return "--";
  }

  private static string Combine(string manufacturer, string model)
  {
    if (string.IsNullOrWhiteSpace(model))
    {
      return string.IsNullOrWhiteSpace(manufacturer) ? "--" : manufacturer;
    }

    if (string.IsNullOrWhiteSpace(manufacturer) ||
        model.StartsWith(manufacturer, StringComparison.OrdinalIgnoreCase))
    {
      return model;
    }

    return $"{manufacturer} {model}";
  }

  private static string GetString(ManagementObject item, string propertyName)
  {
    try
    {
      return (item[propertyName]?.ToString() ?? string.Empty).Trim();
    }
    catch
    {
      return string.Empty;
    }
  }
}

using System;
using System.IO;
using Microsoft.Win32;

namespace SystemMonitor.Services;

/// <summary>
/// Manages the per-user startup entry (HKCU Run). The stored command launches the app
/// with --minimized so a sign-in start stays silent in the notification area.
/// </summary>
public static class StartupManager
{
  private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
  private const string ValueName = "SystemMonitor";
  private const string LaunchArguments = "--minimized";

  /// <summary>True when the Run entry exists and holds a command.</summary>
  public static bool IsApplied()
  {
    try
    {
      using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
      return key?.GetValue(ValueName) is string value && value.Length > 0;
    }
    catch
    {
      return false;
    }
  }

  /// <summary>
  /// Writes or removes the Run entry. Throws <see cref="InvalidOperationException"/>
  /// when Windows refuses the entry or the launch path cannot be resolved, so callers
  /// can revert the checkbox.
  /// </summary>
  public static void Apply(bool enabled)
  {
    if (!enabled)
    {
      using var existing = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
      existing?.DeleteValue(ValueName, throwOnMissingValue: false);
      return;
    }

    var (executable, arguments) = ResolveLaunchCommand();

    using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
        ?? Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);

    key.SetValue(ValueName, $"\"{executable}\" {arguments}", RegistryValueKind.String);

    if (!IsApplied())
    {
      throw new InvalidOperationException("Windows refused to create the startup entry.");
    }
  }

  /// <summary>
  /// Resolves what to launch at sign-in. A single-file Release build runs its own
  /// executable directly; a Debug build runs through the dotnet host, so the entry
  /// assembly (SystemMonitor.dll) has to be passed as an argument.
  /// </summary>
  private static (string Executable, string Arguments) ResolveLaunchCommand()
  {
    var processPath = Environment.ProcessPath;
    if (string.IsNullOrWhiteSpace(processPath))
    {
      throw new InvalidOperationException("The application path could not be determined.");
    }

    if (string.Equals(
            Path.GetFileNameWithoutExtension(processPath),
            "dotnet",
            StringComparison.OrdinalIgnoreCase))
    {
      var assemblyPath = Path.Combine(AppContext.BaseDirectory, "SystemMonitor.dll");
      if (!File.Exists(assemblyPath))
      {
        throw new InvalidOperationException("The application assembly could not be located.");
      }

      return (processPath, $"\"{assemblyPath}\" {LaunchArguments}");
    }

    return (processPath, LaunchArguments);
  }
}

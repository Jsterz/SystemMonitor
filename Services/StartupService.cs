using System.Diagnostics;
using System.Reflection;
using Microsoft.Win32;

namespace SystemMonitor.Services;

public static class StartupService
{
  private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
  private const string ValueName = "SystemMonitor";
  private const string TaskName = "SystemMonitorOverlay";

  // schtasks.exe spawns can take hundreds of milliseconds (longer under
  // antivirus scanning); every entry point here is async so the UI thread
  // never blocks on it.
  public static async Task<bool> IsEnabledAsync()
  {
    try
    {
      if (await ScheduledTaskExistsAsync().ConfigureAwait(false))
      {
        return true;
      }
    }
    catch
    {
      // Fall back to the Run key below.
    }

    return RunEntryExists();
  }

  public static async Task SetEnabledAsync(bool enabled)
  {
    if (!enabled)
    {
      await DeleteScheduledTaskAsync().ConfigureAwait(false);
      RemoveRunEntry();
      return;
    }

    var (executable, arguments) = ResolveLaunchCommand();

    // A scheduled task with highest privileges starts elevated at logon without a
    // UAC prompt. Creating it needs administrator rights, which the app normally has.
    if (await TryCreateScheduledTaskAsync(executable, arguments).ConfigureAwait(false))
    {
      RemoveRunEntry();
      return;
    }

    SetRunEntry(executable, arguments);

    if (!RunEntryExists())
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
      var assemblyPath = Assembly.GetEntryAssembly()?.Location;
      if (string.IsNullOrWhiteSpace(assemblyPath) || !File.Exists(assemblyPath))
      {
        assemblyPath = Path.Combine(AppContext.BaseDirectory, "SystemMonitor.dll");
      }

      if (!File.Exists(assemblyPath))
      {
        throw new InvalidOperationException("The application assembly could not be located.");
      }

      return (processPath, $"\"{assemblyPath}\" --minimized");
    }

    return (processPath, "--minimized");
  }

  private static async Task<bool> ScheduledTaskExistsAsync() =>
      await RunSchtasksAsync("/Query", "/TN", TaskName).ConfigureAwait(false) == 0;

  private static async Task<bool> TryCreateScheduledTaskAsync(string executable, string arguments)
  {
    var action = $"\"{executable}\" {arguments}";
    var exitCode = await RunSchtasksAsync(
        "/Create",
        "/TN", TaskName,
        "/TR", action,
        "/SC", "ONLOGON",
        "/RL", "HIGHEST",
        "/F").ConfigureAwait(false);

    // schtasks can report success without registering anything, so verify.
    return exitCode == 0 && await ScheduledTaskExistsAsync().ConfigureAwait(false);
  }

  private static async Task DeleteScheduledTaskAsync()
  {
    try
    {
      if (await ScheduledTaskExistsAsync().ConfigureAwait(false))
      {
        await RunSchtasksAsync("/Delete", "/TN", TaskName, "/F").ConfigureAwait(false);
      }
    }
    catch
    {
      // The task may already be gone.
    }
  }

  private static bool RunEntryExists()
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

  private static void SetRunEntry(string executable, string arguments)
  {
    using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
        ?? Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);

    key.SetValue(ValueName, $"\"{executable}\" {arguments}", RegistryValueKind.String);
  }

  private static void RemoveRunEntry()
  {
    using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
    key?.DeleteValue(ValueName, throwOnMissingValue: false);
  }

  private static async Task<int> RunSchtasksAsync(params string[] arguments)
  {
    Process? process = null;

    try
    {
      var startInfo = new ProcessStartInfo("schtasks.exe")
      {
        UseShellExecute = false,
        CreateNoWindow = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true
      };

      foreach (var argument in arguments)
      {
        startInfo.ArgumentList.Add(argument);
      }

      process = Process.Start(startInfo);
      if (process is null)
      {
        return -1;
      }

      // Drain both streams concurrently so schtasks cannot block on a
      // full pipe while we wait for it to exit.
      var standardOutput = process.StandardOutput.ReadToEndAsync();
      var standardError = process.StandardError.ReadToEndAsync();

      using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));

      try
      {
        await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
      }
      catch (OperationCanceledException)
      {
        try
        {
          process.Kill(entireProcessTree: true);
        }
        catch
        {
          // Best effort: the process may have exited in the meantime.
        }

        await Task.WhenAll(standardOutput, standardError).ConfigureAwait(false);
        return -1;
      }

      await Task.WhenAll(standardOutput, standardError).ConfigureAwait(false);
      return process.ExitCode;
    }
    catch (Exception)
    {
      return -1;
    }
    finally
    {
      process?.Dispose();
    }
  }
}

using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Microsoft.Win32;

namespace SystemMonitor.Services;

/// <summary>The winget operation to run for an optional prerequisite.</summary>
public enum PrerequisiteAction
{
  /// <summary>Install the prerequisite package.</summary>
  Install,

  /// <summary>Uninstall the prerequisite package.</summary>
  Uninstall,
}

/// <summary>Outcome of a prerequisite install or uninstall attempt.</summary>
/// <param name="Success">True when winget exited with code 0.</param>
/// <param name="Message">User-facing outcome message.</param>
public readonly record struct PrerequisiteResult(bool Success, string Message);

/// <summary>
/// Detects, installs and uninstalls the optional PawnIO kernel driver. Detection reads the
/// registry directly so a mid-session install is visible, unlike LibreHardwareMonitor's
/// statically cached PawnIO version.
/// </summary>
public static class PrerequisiteService
{
  /// <summary>The winget package identifier for PawnIO.</summary>
  public const string PawnIoPackageId = "namazso.PawnIO";

  private const string UninstallKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO";
  private const string DisplayVersionValueName = "DisplayVersion";
  private const string WingetNotFoundMessage =
      "winget was not found. Install App Installer from the Microsoft Store, or get PawnIO from https://pawnio.eu.";
  private const string TimeoutMessage = "winget did not finish within 5 minutes.";
  private static readonly TimeSpan WingetTimeout = TimeSpan.FromMinutes(5);

  /// <summary>
  /// Reads the installed PawnIO version from the uninstall registry key, checking the default
  /// registry view first and then the 64-bit view. Returns null when PawnIO is not installed
  /// or the registry cannot be read.
  /// </summary>
  public static Version? GetPawnIoVersion()
  {
    try
    {
      using var key = Registry.LocalMachine.OpenSubKey(UninstallKeyPath, writable: false);
      var version = ParseVersion(key?.GetValue(DisplayVersionValueName) as string);
      if (version is not null)
      {
        return version;
      }
    }
    catch
    {
      // Fall through to the explicit 64-bit view.
    }

    try
    {
      using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
      using var key = baseKey.OpenSubKey(UninstallKeyPath, writable: false);
      return ParseVersion(key?.GetValue(DisplayVersionValueName) as string);
    }
    catch
    {
      return null;
    }
  }

  /// <summary>Parses a registry DisplayVersion string, returning null when it is missing or invalid.</summary>
  internal static Version? ParseVersion(string? displayVersion) =>
      Version.TryParse(displayVersion, out var version) ? version : null;

  /// <summary>Builds the winget argument string for the given action.</summary>
  public static string BuildArguments(PrerequisiteAction action) =>
      action == PrerequisiteAction.Install
          ? $"install --id {PawnIoPackageId} --exact --silent --accept-package-agreements --accept-source-agreements"
          : $"uninstall --id {PawnIoPackageId} --exact --silent";

  /// <summary>
  /// Turns a winget exit code and captured stderr into a user-facing result. A non-zero exit
  /// reports the first non-empty stderr line, or the exit code when stderr is blank.
  /// </summary>
  internal static PrerequisiteResult InterpretResult(PrerequisiteAction action, int exitCode, string? errorText)
  {
    if (exitCode == 0)
    {
      return action == PrerequisiteAction.Install
          ? new PrerequisiteResult(true, "PawnIO installed. Restart System Monitor to show CPU temperature.")
          : new PrerequisiteResult(true, "PawnIO uninstalled.");
    }

    var detail = FirstNonEmptyLine(errorText) ?? $"winget exited with code {exitCode}.";
    return new PrerequisiteResult(false, FailurePrefix(action) + detail);
  }

  /// <summary>Installs PawnIO with winget. Never throws; failures are returned as a result.</summary>
  public static Task<PrerequisiteResult> InstallPawnIoAsync() => RunAsync(PrerequisiteAction.Install);

  /// <summary>Uninstalls PawnIO with winget. Never throws; failures are returned as a result.</summary>
  public static Task<PrerequisiteResult> UninstallPawnIoAsync() => RunAsync(PrerequisiteAction.Uninstall);

  private static string FailurePrefix(PrerequisiteAction action) =>
      action == PrerequisiteAction.Install
          ? "PawnIO could not be installed: "
          : "PawnIO could not be uninstalled: ";

  private static string? FirstNonEmptyLine(string? text)
  {
    if (string.IsNullOrWhiteSpace(text))
    {
      return null;
    }

    foreach (var line in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
    {
      var trimmed = line.Trim();
      if (trimmed.Length > 0)
      {
        return trimmed;
      }
    }

    return null;
  }

  private static async Task<PrerequisiteResult> RunAsync(PrerequisiteAction action)
  {
    try
    {
      var startInfo = new ProcessStartInfo
      {
        FileName = "winget",
        Arguments = BuildArguments(action),
        // Run inside the runtime folder, never the inherited current
        // directory, so anything winget drops relative to its working
        // directory lands beside the app.
        WorkingDirectory = RuntimeFolder.DirectoryPath,
        UseShellExecute = false,
        CreateNoWindow = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        StandardOutputEncoding = Encoding.UTF8,
        StandardErrorEncoding = Encoding.UTF8,
      };

      using var process = new Process { StartInfo = startInfo };
      process.Start();

      var stdoutTask = process.StandardOutput.ReadToEndAsync();
      var stderrTask = process.StandardError.ReadToEndAsync();

      using var timeout = new CancellationTokenSource(WingetTimeout);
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
          // The process may already have exited.
        }

        return new PrerequisiteResult(false, TimeoutMessage);
      }

      var stderr = await stderrTask.ConfigureAwait(false);
      await stdoutTask.ConfigureAwait(false);
      return InterpretResult(action, process.ExitCode, stderr);
    }
    catch (Win32Exception)
    {
      return new PrerequisiteResult(false, WingetNotFoundMessage);
    }
    catch (Exception ex)
    {
      return new PrerequisiteResult(false, FailurePrefix(action) + ex.Message);
    }
  }
}

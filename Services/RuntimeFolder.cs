namespace SystemMonitor.Services;

/// <summary>
/// The single definition of the runtime folder: the directory the
/// executable runs from. Everything the app creates, uses, or logs for
/// itself (settings, tracker state, backups, temp files, child-process
/// working directory) lives here, so the setup stays portable — copy
/// the folder, or the files with the .exe.
/// </summary>
internal static class RuntimeFolder
{
  /// <summary>The runtime directory itself (the executable's folder).</summary>
  internal static readonly string DirectoryPath = ResolveDirectory();

  /// <summary>Returns <paramref name="fileName"/> inside the runtime folder.</summary>
  internal static string GetFilePath(string fileName) =>
      Path.Combine(DirectoryPath, fileName);

  private static string ResolveDirectory()
  {
    var processPath = Environment.ProcessPath;

    // For a single-file Release build, ProcessPath is the real executable.
    // When launched as `dotnet SystemMonitor.dll`, fall back to the app folder.
    if (!string.IsNullOrWhiteSpace(processPath) &&
        !string.Equals(
            Path.GetFileNameWithoutExtension(processPath),
            "dotnet",
            StringComparison.OrdinalIgnoreCase))
    {
      var directory = Path.GetDirectoryName(processPath);
      if (!string.IsNullOrWhiteSpace(directory))
      {
        return directory;
      }
    }

    return AppContext.BaseDirectory;
  }
}

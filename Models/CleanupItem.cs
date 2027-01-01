namespace SystemMonitor.Models;

/// <summary>The resource area a cleanup item belongs to.</summary>
public enum CleanupScope
{
  /// <summary>System memory (RAM).</summary>
  Ram,

  /// <summary>Video memory (VRAM).</summary>
  Vram,

  /// <summary>Disk storage.</summary>
  Storage,

  /// <summary>Notification-area (system tray) icon entries stored in the registry.</summary>
  SystemTray,
}

/// <summary>The action performed when a cleanup item is executed.</summary>
public enum CleanupItemKind
{
  /// <summary>Run a full .NET garbage collection inside System Monitor.</summary>
  CollectGarbage,

  /// <summary>Trim the working set of a running process without closing it.</summary>
  TrimProcess,

  /// <summary>Close a running process.</summary>
  CloseProcess,

  /// <summary>Delete a single file.</summary>
  DeleteFile,

  /// <summary>Delete a directory tree.</summary>
  DeleteDirectory,

  /// <summary>Delete a registry key tree.</summary>
  DeleteRegistryKey,

  /// <summary>Write a DWORD value to the registry.</summary>
  SetRegistryDword,
}

/// <summary>A single suggested cleanup action shown to the user.</summary>
public sealed class CleanupItem
{
  /// <summary>The action to perform.</summary>
  public CleanupItemKind Kind { get; init; }

  /// <summary>The resource area this item belongs to.</summary>
  public CleanupScope Scope { get; init; }

  /// <summary>Short user-facing title.</summary>
  public string Title { get; init; } = "";

  /// <summary>User-facing explanation of what the action does.</summary>
  public string Description { get; init; } = "";

  /// <summary>Publisher of a process item; empty when unknown or not applicable.</summary>
  public string Publisher { get; init; } = "";

  /// <summary>File or directory path for file-system items; null otherwise.</summary>
  public string? TargetPath { get; init; }

  /// <summary>Executable file path of a process item to reveal in Explorer; null for non-process items or unknown paths.</summary>
  public string? OpenPath { get; init; }

  /// <summary>Process identifier for process items; 0 otherwise.</summary>
  public int ProcessId { get; init; }

  /// <summary>
  /// Process start time (UTC) recorded when the item was scanned; <see cref="default(DateTime)"/>
  /// when not recorded and the staleness check should be skipped.
  /// </summary>
  public DateTime ProcessStartTimeUtc { get; init; }

  /// <summary>
  /// Newest last-write time (UTC) of the scanned file or directory tree; <see cref="default(DateTime)"/>
  /// when not recorded and the staleness check should be skipped.
  /// </summary>
  public DateTime LastWriteTimeUtc { get; init; }

  /// <summary>Estimated number of bytes freed by the action.</summary>
  public long SizeBytes { get; init; }

  /// <summary>Dedicated video memory (VRAM) held by the process, in bytes; 0 when none.</summary>
  public long VramBytes { get; init; }

  /// <summary>
  /// When true, a windowless process may be terminated when it holds idle VRAM.
  /// Windowed processes are still closed gracefully.
  /// </summary>
  public bool ForceClose { get; init; }

  /// <summary>When true, deleting this empty directory also deletes ancestor folders that become empty, stopping at user-profile/scan roots.</summary>
  public bool PruneEmptyParents { get; init; }

  /// <summary>HKCU-relative registry key path; null for non-registry items.</summary>
  public string? RegistryPath { get; init; }

  /// <summary>Value name for <see cref="CleanupItemKind.SetRegistryDword"/>; null otherwise.</summary>
  public string? RegistryValueName { get; init; }

  /// <summary>Value written by <see cref="CleanupItemKind.SetRegistryDword"/>; 0 otherwise.</summary>
  public int RegistryValue { get; init; }
}

/// <summary>The outcome of executing a set of cleanup items.</summary>
public sealed class CleanupResult
{
  /// <summary>The items that were removed or completed successfully.</summary>
  public IReadOnlyList<CleanupItem> RemovedItems { get; init; } = Array.Empty<CleanupItem>();

  /// <summary>User-facing error messages for items that could not be completed.</summary>
  public IReadOnlyList<string> Errors { get; init; } = Array.Empty<string>();

  /// <summary>Total number of bytes freed.</summary>
  public long FreedBytes { get; init; }

  /// <summary>Number of items that were removed or completed successfully.</summary>
  public int RemovedCount => RemovedItems.Count;

  /// <summary>Number of items that failed.</summary>
  public int FailedCount => Errors.Count;
}

using System.Text.Json;
using System.Text.Json.Serialization;
using SystemMonitor.Models;

namespace SystemMonitor.Services;

public sealed class SettingsService : ISettingsStore
{
  private static readonly JsonSerializerOptions JsonOptions = new()
  {
    WriteIndented = true,
    Converters = { new LenientEnumConverter<OverlayCorner>() }
  };

  // Settings always live in the runtime folder (see RuntimeFolder):
  // created, used, and backed up there only. Existing files from the
  // previous per-user locations are migrated here on first run (see
  // MigrateLegacySettings).
  internal static readonly string DefaultSettingsPath =
      RuntimeFolder.GetFilePath("SystemMonitor.json");

  private static readonly string LegacyLocalSettingsPath = Path.Combine(
      Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
      "SystemMonitor",
      "settings.json");

  private static readonly string LegacyRoamingSettingsPath = Path.Combine(
      Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
      "SystemMonitor",
      "settings.json");

  private readonly string[] _legacySettingsPaths;

  public SettingsService()
      : this(DefaultSettingsPath, LegacyLocalSettingsPath, LegacyRoamingSettingsPath)
  {
  }

  internal SettingsService(string settingsPath)
      : this(settingsPath, Array.Empty<string>())
  {
  }

  internal SettingsService(string settingsPath, params string[] legacySettingsPaths)
  {
    SettingsPath = settingsPath;
    _legacySettingsPaths = (legacySettingsPaths ?? Array.Empty<string>())
        .Where(path => !string.IsNullOrWhiteSpace(path))
        .ToArray();
  }

  public string SettingsPath { get; }

  public bool Exists
  {
    get
    {
      MigrateLegacySettings();
      return File.Exists(SettingsPath);
    }
  }

  public SettingsLoadResult Load()
  {
    MigrateLegacySettings();

    if (!File.Exists(SettingsPath))
    {
      return new SettingsLoadResult(new AppSettings(), SettingsLoadStatus.Missing);
    }

    try
    {
      var json = File.ReadAllText(SettingsPath);
      var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
      settings.Normalize();
      return new SettingsLoadResult(settings, SettingsLoadStatus.Loaded);
    }
    catch (JsonException)
    {
      return RecoverCorruptSettings();
    }
    catch (NotSupportedException)
    {
      return RecoverCorruptSettings();
    }
    catch (Exception ex)
    {
      // The file exists but could not be read (locked, denied, IO error).
      // Leave it exactly as-is: this is not corruption, and renaming or
      // rewriting it could lose data.
      return new SettingsLoadResult(
          new AppSettings(),
          SettingsLoadStatus.Failed,
          $"Settings at \"{SettingsPath}\" could not be read: {ex.Message}");
    }
  }

  /// <summary>
  /// Parks an unparseable settings file beside itself, then returns
  /// defaults. A failed backup never changes the outcome.
  /// </summary>
  private SettingsLoadResult RecoverCorruptSettings()
  {
    var backupPath = BackupCorruptSettings();

    var message = backupPath is null
        ? $"Settings at \"{SettingsPath}\" could not be parsed and no backup could be written; defaults were loaded."
        : $"Settings at \"{SettingsPath}\" could not be parsed. The file was backed up to \"{backupPath}\"; defaults were loaded.";

    return new SettingsLoadResult(new AppSettings(), SettingsLoadStatus.CorruptRecovered, message);
  }

  /// <summary>
  /// Writes settings atomically: the JSON goes to a unique sibling temp
  /// file that is flushed to disk, then replaces the destination in one
  /// move. A failure leaves any existing settings file untouched and is
  /// reported through <see cref="SettingsSaveResult"/>; the in-memory
  /// values remain in effect for this session regardless.
  /// </summary>
  public SettingsSaveResult Save(AppSettings settings)
  {
    var tempPath = SettingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";

    try
    {
      var directory = Path.GetDirectoryName(SettingsPath);
      if (!string.IsNullOrEmpty(directory))
      {
        Directory.CreateDirectory(directory);
      }

      var json = JsonSerializer.Serialize(settings, JsonOptions);

      using (var stream = new FileStream(
          tempPath,
          FileMode.CreateNew,
          FileAccess.Write,
          FileShare.None))
      using (var writer = new StreamWriter(stream))
      {
        writer.Write(json);
        writer.Flush();
        stream.Flush(flushToDisk: true);
      }

      File.Move(tempPath, SettingsPath, overwrite: true);
      return SettingsSaveResult.Success;
    }
    catch (Exception ex)
    {
      // Settings are optional; keep running with the values already in
      // memory. Only the temp file is removed — an existing destination
      // file is never deleted.
      try
      {
        if (File.Exists(tempPath))
        {
          File.Delete(tempPath);
        }
      }
      catch (Exception)
      {
        // Best effort: a stray temp file must not mask the save failure.
      }

      return SettingsSaveResult.Failure("Settings could not be saved: " + ex.Message);
    }
  }

  /// <summary>
  /// Copies an unparseable settings file to a timestamped
  /// <c>.corrupt-&lt;timestamp&gt;.bak</c> sibling and returns the backup
  /// path. A previous recovery copy is never overwritten: repeated failures
  /// within the same second fall back to a counter suffix. Returns
  /// <c>null</c> when no backup could be written.
  /// </summary>
  private string? BackupCorruptSettings()
  {
    var timestamp = DateTime.Now.ToString("yyyyMMddHHmmss");

    try
    {
      if (!File.Exists(SettingsPath))
      {
        return null;
      }

      for (var attempt = 0; attempt < 100; attempt++)
      {
        var candidate = attempt == 0
            ? SettingsPath + ".corrupt-" + timestamp + ".bak"
            : SettingsPath + ".corrupt-" + timestamp + "-" + attempt + ".bak";

        if (File.Exists(candidate))
        {
          continue;
        }

        File.Copy(SettingsPath, candidate, overwrite: false);
        return candidate;
      }
    }
    catch (Exception)
    {
      // A failed backup must not block startup with defaults.
    }

    return null;
  }

  private void MigrateLegacySettings()
  {
    // An existing destination is never overwritten, and a redirected path
    // (tests) has no legacy sources, so the user's real files stay put.
    if (File.Exists(SettingsPath) || _legacySettingsPaths.Length == 0)
    {
      return;
    }

    foreach (var source in _legacySettingsPaths)
    {
      try
      {
        if (!File.Exists(source))
        {
          continue;
        }

        var directory = Path.GetDirectoryName(SettingsPath);
        if (!string.IsNullOrEmpty(directory))
        {
          Directory.CreateDirectory(directory);
        }

        // Move never overwrites an existing destination; one that appeared
        // in the meantime fails and leaves the source untouched.
        File.Move(source, SettingsPath, overwrite: false);
        return;
      }
      catch (Exception)
      {
        // A failed migration leaves the old file untouched; try the next
        // candidate location.
      }
    }
  }

  /// <summary>
  /// Enum converter matching <see cref="JsonStringEnumConverter"/>'s output
  /// (PascalCase strings) but never throwing on read: an unrecognized name
  /// or an out-of-range number (hand-edited file) yields the enum's first
  /// member instead of failing the whole load.
  /// </summary>
  private sealed class LenientEnumConverter<TEnum> : JsonConverter<TEnum>
      where TEnum : struct, Enum
  {
    // Route explicit JSON nulls through Read so an unknown/null corner in a
    // hand-edited file falls back to the default instead of discarding the
    // whole settings file.
    public override bool HandleNull => true;

    public override TEnum Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
      if (reader.TokenType == JsonTokenType.String)
      {
        var name = reader.GetString();

        if (!string.IsNullOrEmpty(name) &&
            Enum.TryParse(name, ignoreCase: true, out TEnum value) &&
            Enum.IsDefined(value))
        {
          return value;
        }
      }
      else if (reader.TokenType == JsonTokenType.Number &&
          reader.TryGetInt32(out var numericValue) &&
          Enum.IsDefined(typeof(TEnum), numericValue))
      {
        return (TEnum)Enum.ToObject(typeof(TEnum), numericValue);
      }

      return default;
    }

    public override void Write(Utf8JsonWriter writer, TEnum value, JsonSerializerOptions options)
    {
      writer.WriteStringValue(value.ToString());
    }
  }
}

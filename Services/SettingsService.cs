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

  private static readonly string ApplicationDirectory = ResolveApplicationDirectory();

  // Settings live next to the executable (SystemMonitor.json in the
  // runtime directory) so the setup is portable and easy to find/edit:
  // copy the folder, or the .json with the .exe. Existing files from the
  // previous per-user locations are migrated here on first run (see
  // MigrateLegacySettings).
  internal static readonly string DefaultSettingsPath = Path.Combine(
      ApplicationDirectory,
      "SystemMonitor.json");

  private static readonly string LocalSettingsPath = Path.Combine(
      Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
      "SystemMonitor",
      "settings.json");

  private static readonly string LegacySettingsPath = Path.Combine(
      Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
      "SystemMonitor",
      "settings.json");

  public SettingsService()
      : this(DefaultSettingsPath)
  {
  }

  internal SettingsService(string settingsPath)
  {
    SettingsPath = settingsPath;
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

  public AppSettings Load()
  {
    try
    {
      MigrateLegacySettings();

      if (!File.Exists(SettingsPath))
      {
        return new AppSettings();
      }

      var json = File.ReadAllText(SettingsPath);
      var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
      settings.Normalize();
      return settings;
    }
    catch (Exception)
    {
      // The file could not be parsed (truncated write, stray edit). Park it
      // next to itself before falling back to defaults so the user's data
      // is never silently destroyed.
      try
      {
        if (File.Exists(SettingsPath))
        {
          BackupCorruptSettings();
        }
      }
      catch (Exception)
      {
        // A failed backup must not block startup with defaults.
      }

      return new AppSettings();
    }
  }

  /// <summary>
  /// Writes settings to the .json file. Returns false when the write
  /// failed so callers can surface it; the in-memory values remain in
  /// effect for this session regardless.
  /// </summary>
  public bool Save(AppSettings settings)
  {
    try
    {
      var directory = Path.GetDirectoryName(SettingsPath)!;
      Directory.CreateDirectory(directory);

      var json = JsonSerializer.Serialize(settings, JsonOptions);
      File.WriteAllText(SettingsPath, json);
      return true;
    }
    catch (Exception)
    {
      // Settings are optional; keep running with the values already in memory.
      return false;
    }
  }

  /// <summary>
  /// Copies an unparseable settings file to a timestamped
  /// <c>.corrupt-&lt;timestamp&gt;.bak</c> sibling. A previous recovery copy
  /// is never overwritten: repeated failures within the same second fall
  /// back to a counter suffix.
  /// </summary>
  private void BackupCorruptSettings()
  {
    var timestamp = DateTime.Now.ToString("yyyyMMddHHmmss");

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
      return;
    }
  }

  private static string ResolveApplicationDirectory()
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

  private void MigrateLegacySettings()
  {
    // Only the real per-user file migrates; a redirected path (tests) must
    // never move the user's actual settings.
    if (!string.Equals(SettingsPath, DefaultSettingsPath, StringComparison.OrdinalIgnoreCase) ||
        File.Exists(SettingsPath))
    {
      return;
    }

    foreach (var source in new[] { LocalSettingsPath, LegacySettingsPath })
    {
      try
      {
        if (!File.Exists(source))
        {
          continue;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.Move(source, SettingsPath);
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

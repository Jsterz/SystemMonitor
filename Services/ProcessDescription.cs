using System;
using System.Collections.Generic;
using System.Linq;

namespace SystemMonitor.Services;

/// <summary>Facts about a process used to build a human-readable description.</summary>
public sealed record ProcessFacts(
    string Name,
    int ProcessId,
    string? ExecutablePath = null,
    string? FileDescription = null,
    string? CompanyName = null,
    string? ParentName = null,
    int ParentProcessId = 0,
    bool HasWindow = false);

/// <summary>Separate process purpose and publisher text for display.</summary>
public sealed record ProcessDescriptionParts(string Purpose, string? Publisher);

/// <summary>Builds plain-language descriptions of what a process is and who publishes it.</summary>
public static class ProcessDescription
{
  private static readonly Dictionary<string, string> KnownPurposes = new(StringComparer.OrdinalIgnoreCase)
  {
    ["firefox"] = "Web browser (Mozilla Firefox)",
    ["chrome"] = "Web browser (Google Chrome)",
    ["msedge"] = "Web browser (Microsoft Edge)",
    ["brave"] = "Web browser (Brave)",
    ["opera"] = "Web browser (Opera)",
    ["devenv"] = "Visual Studio, Microsoft's code editor and debugger (IDE)",
    ["code"] = "Visual Studio Code, a source code editor",
    ["idea64"] = "IntelliJ IDEA, a Java IDE from JetBrains",
    ["rider64"] = "JetBrains Rider, a .NET IDE",
    ["pycharm64"] = "PyCharm, a Python IDE from JetBrains",
    ["webstorm64"] = "WebStorm, a JavaScript IDE from JetBrains",
    ["python"] = "Python interpreter, often running a script, local AI model or tool",
    ["pythonw"] = "Python interpreter running without a console window",
    ["node"] = "Node.js runtime, often running a web or Electron app",
    ["ollama"] = "Ollama, a local AI model runner",
    ["blender"] = "Blender, a 3D modelling and rendering app",
    ["steam"] = "Steam, the game store and launcher",
    ["steamwebhelper"] = "Steam's built-in web browser helper",
    ["discord"] = "Discord, a voice and text chat app",
    ["spotify"] = "Spotify, a music streaming app",
    ["vlc"] = "VLC media player",
    ["obs64"] = "OBS Studio, a screen recorder and streamer",
    ["ms-teams"] = "Microsoft Teams, a chat and meeting app",
    ["docker desktop"] = "Docker Desktop, a container manager",
    ["powershell"] = "PowerShell, a command-line shell",
    ["pwsh"] = "PowerShell, a command-line shell",
    ["cmd"] = "Windows Command Prompt",
    ["wmplayer"] = "Windows Media Player",
    ["onedrive"] = "Microsoft OneDrive, file sync",
  };

  private static readonly HashSet<string> UninformativeDescriptions = new(StringComparer.OrdinalIgnoreCase)
  {
    "bun",
    "node",
    "node.js",
    "electron",
    "deno",
    "dotnet",
    ".net",
    "java",
    "runtime",
    "unknown",
    "program",
    "application",
    "app",
  };

  /// <summary>Returns the catalog purpose for a process name, or null when unknown.</summary>
  internal static string? KnownPurpose(string? processName)
  {
    if (string.IsNullOrWhiteSpace(processName))
    {
      return null;
    }

    string key = processName.Trim();
    if (key.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
    {
      key = key[..^4];
    }

    return KnownPurposes.TryGetValue(key, out string? purpose) ? purpose : null;
  }

  /// <summary>Returns the process purpose and publisher as separate parts. Purpose is never null or empty.</summary>
  public static ProcessDescriptionParts DescribeParts(ProcessFacts facts)
  {
    ArgumentNullException.ThrowIfNull(facts);

    string purposeText = KnownPurpose(facts.Name)
        ?? UsefulFileDescription(facts)
        ?? EstimatePurpose(facts);
    string? publisher = Clean(facts.CompanyName);

    if (publisher is not null && publisher.Equals(purposeText, StringComparison.OrdinalIgnoreCase))
    {
      publisher = null;
    }

    return new ProcessDescriptionParts(purposeText, publisher);
  }

  /// <summary>Describes a process purpose and publisher on one short line. Never returns null or empty.</summary>
  public static string Describe(ProcessFacts facts)
  {
    var parts = DescribeParts(facts);
    return parts.Publisher is null
        ? $"{parts.Purpose}."
        : $"{parts.Purpose}. Publisher: {parts.Publisher}.";
  }

  private static string? UsefulFileDescription(ProcessFacts facts)
  {
    string? description = Clean(facts.FileDescription);
    if (description is null || UninformativeDescriptions.Contains(description))
    {
      return null;
    }

    string? name = Clean(facts.Name);
    if (name is not null &&
        name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
    {
      name = name[..^4];
    }

    if (name is not null && description.Equals(name, StringComparison.OrdinalIgnoreCase))
    {
      return null;
    }

    return description;
  }

  private static string EstimatePurpose(ProcessFacts facts)
  {
    string name = facts.Name.Trim();
    if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
    {
      name = name[..^4];
    }

    string lower = name.ToLowerInvariant();
    if (lower is "opencode-cli" or "opencode")
    {
      return "Assumed command-line AI coding assistant (OpenCode), estimated from its name";
    }

    if (lower.EndsWith("-cli", StringComparison.Ordinal) ||
        lower.EndsWith("_cli", StringComparison.Ordinal) ||
        lower == "cli")
    {
      string stem = lower == "cli"
          ? "the command line"
          : $"for {DisplayName(name[..^4])}";
      return $"Assumed command-line tool {stem}, estimated from its name";
    }

    string display = DisplayName(name);
    return facts.HasWindow
        ? $"Assumed desktop app ({display}), estimated from its name"
        : $"Assumed background helper or service ({display}), estimated from its name";
  }

  private static string DisplayName(string name)
  {
    string spaced = new string(name.Select(c => c is '-' or '_' ? ' ' : c).ToArray()).Trim();
    if (spaced.Length == 0)
    {
      return name;
    }

    return char.ToUpperInvariant(spaced[0]) + spaced[1..];
  }

  private static string? Clean(string? value)
  {
    if (string.IsNullOrWhiteSpace(value))
    {
      return null;
    }

    return value.Trim();
  }
}

using System;
using System.Collections.Generic;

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

/// <summary>Builds plain-language descriptions of what a process is and whether closing it is safe.</summary>
public static class ProcessDescription
{
  private const string UnknownLocation = "File: could not be read (the process may be elevated or protected).";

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

  /// <summary>Describes a process in plain language. Never returns null or empty.</summary>
  public static string Describe(ProcessFacts facts)
  {
    ArgumentNullException.ThrowIfNull(facts);

    var parts = new List<string>(5);
    string? purpose = KnownPurpose(facts.Name);
    string? fileDescription = Clean(facts.FileDescription);
    string? company = Clean(facts.CompanyName);
    string? path = Clean(facts.ExecutablePath);
    string? parent = Clean(facts.ParentName);
    bool hasParent = facts.ParentProcessId > 4;

    // 1. Purpose
    if (purpose is not null)
    {
      parts.Add(purpose + ".");
    }
    else if (fileDescription is not null)
    {
      parts.Add(fileDescription + ".");
    }
    else
    {
      parts.Add($"Unknown program: System Monitor has no description for \"{facts.Name}\".");
    }

    // 2. Publisher
    if (company is not null)
    {
      parts.Add($"Publisher: {company}.");
    }

    // 3. Location
    parts.Add(path is not null ? $"File: {path}." : UnknownLocation);

    // 4. Origin
    if (hasParent)
    {
      parts.Add(parent is not null
          ? $"Started by {parent} (PID {facts.ParentProcessId})."
          : $"Started by PID {facts.ParentProcessId}.");
    }

    // 5. Safety
    if (facts.HasWindow)
    {
      parts.Add("It has a window, so closing it is like closing that window — save your work first.");
    }
    else if (hasParent && parent is not null
        && !IsShellParent(parent))
    {
      parts.Add($"It is a background helper started by {parent}; closing it may stop part of that program.");
    }
    else if (purpose is null)
    {
      parts.Add("It is an unknown background process: closing it is usually safe, but a program that depends on it may stop working.");
    }
    else
    {
      parts.Add("It runs in the background; closing it is usually safe, but a feature you are using may stop.");
    }

    return string.Join(" ", parts);
  }

  private static bool IsShellParent(string parentName) =>
      string.Equals(parentName, "explorer", StringComparison.OrdinalIgnoreCase)
      || string.Equals(parentName, "services", StringComparison.OrdinalIgnoreCase);

  private static string? Clean(string? value)
  {
    if (string.IsNullOrWhiteSpace(value))
    {
      return null;
    }

    return value.Trim();
  }
}

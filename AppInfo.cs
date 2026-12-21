using System;
using System.Reflection;

namespace SystemMonitor;

/// <summary>App identity shown on the About page. The version text is derived from the assembly version.</summary>
public static class AppInfo
{
    public const string AppName = "System Monitor";

    public const string DeveloperName = "Jsterz";

    public const string DeveloperTitle = "Developer · Remote";

    public const string WebsiteUrl = "";

    public const string WebsiteDisplay = "";

    /// <summary>Display version built from the assembly version's major and minor parts, e.g. "v1.0".</summary>
    public static string VersionText { get; } = FormatVersion();

    private static string FormatVersion()
    {
        var version = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0);
        var major = Math.Max(0, version.Major);
        var minor = Math.Max(0, version.Minor);
        return $"v{major}.{minor}";
    }
}

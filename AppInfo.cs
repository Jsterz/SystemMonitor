using System;
using System.Reflection;

namespace SystemMonitor;

/// <summary>App identity shown on the About page. The version text is derived from the assembly version.</summary>
public static class AppInfo
{
    /// <summary>Display version built from the assembly version's major and minor parts, e.g. "v1.1".</summary>
    public static string VersionText { get; } = FormatVersion();

    private static string FormatVersion()
    {
        var version = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 1);
        var major = Math.Max(0, version.Major);
        var minor = Math.Max(0, version.Minor);
        return $"v{major}.{minor}";
    }
}

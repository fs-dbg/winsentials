using System;
using System.Reflection;

namespace Winsentials.Core;

internal static class AppInfo
{
    public const string Name = "winsentials";

    /// <summary>Informational version without the "+commit" build metadata suffix.</summary>
    public static string Version { get; } = ReadVersion();

    private static string ReadVersion()
    {
        var attribute = typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
        string version = attribute?.InformationalVersion ?? typeof(AppInfo).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
        int plus = version.IndexOf('+');
        return plus >= 0 ? version[..plus] : version;
    }
}

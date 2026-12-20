using System;
using System.IO;
using Microsoft.Win32;

namespace Winsentials.Core;

internal enum StartupState
{
    Off,

    /// <summary>Registered and pointing at this executable.</summary>
    On,

    /// <summary>Registered, but pointing at an executable that moved or no longer exists.</summary>
    Stale,
}

/// <summary>"Launch with Windows" through HKCU\...\Run (no admin rights, no scheduled task, no service).</summary>
internal static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "winsentials";

    private static string CurrentExe => Environment.ProcessPath ?? string.Empty;

    public static StartupState GetState()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey);
            if (key?.GetValue(ValueName) is not string value || value.Length == 0) return StartupState.Off;

            string registered = ExtractPath(value);
            bool matches = string.Equals(registered, CurrentExe, StringComparison.OrdinalIgnoreCase) && File.Exists(registered);
            return matches ? StartupState.On : StartupState.Stale;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            Log.Warn("Could not read the startup registration", ex);
            return StartupState.Off;
        }
    }

    /// <summary>Throws if the registry can't be written; callers show the error.</summary>
    public static void Set(bool enabled)
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
        if (enabled)
            key.SetValue(ValueName, $"\"{CurrentExe}\" --minimized", RegistryValueKind.String);
        else
            key.DeleteValue(ValueName, throwOnMissingValue: false);
    }

    private static string ExtractPath(string command)
    {
        command = command.Trim();
        if (command.StartsWith('"'))
        {
            int end = command.IndexOf('"', 1);
            return end > 0 ? command[1..end] : command[1..];
        }
        int space = command.IndexOf(' ');
        return space > 0 ? command[..space] : command;
    }
}

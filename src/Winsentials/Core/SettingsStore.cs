using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Winsentials.Core;

/// <summary>Application-wide settings. Utility settings live in their own files, see <see cref="Utility"/>.</summary>
internal sealed class AppSettings
{
    public int SchemaVersion { get; set; } = 1;

    /// <summary>The one-time "still running in the tray" balloon has been shown.</summary>
    public bool TrayHintShown { get; set; }
}

[JsonSerializable(typeof(AppSettings))]
internal sealed partial class AppJson : JsonSerializerContext
{
    public static AppJson Instance { get; } = new(JsonDefaults.Create());
}

/// <summary>
/// JSON persistence under %AppData%\winsentials. Missing files give defaults, corrupted files are moved to
/// "*.bad" (so nothing is lost) and replaced by defaults, and writes are atomic and skipped when nothing changed.
/// </summary>
internal static class SettingsStore
{
    private static readonly UTF8Encoding Utf8 = new(false);
    private static readonly Dictionary<string, string> LastText = new(StringComparer.OrdinalIgnoreCase);

    public static string Root { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "winsentials");

    public static string LogFile => Path.Combine(Root, "winsentials.log");
    public static string AppSettingsFile => Path.Combine(Root, "settings.json");
    public static string UtilityFile(string utilityId) => Path.Combine(Root, "utilities", utilityId + ".json");

    public static T Load<T>(string path, JsonTypeInfo<T> typeInfo) where T : class, new()
    {
        string text;
        try
        {
            if (!File.Exists(path)) return new T();
            text = File.ReadAllText(path, Utf8);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error($"Could not read {path}; using defaults", ex);
            return new T();
        }

        try
        {
            T value = JsonSerializer.Deserialize(text, typeInfo) ?? throw new JsonException("the file contains null");
            LastText[path] = text;
            return value;
        }
        catch (JsonException ex)
        {
            Log.Warn($"{path} is unreadable and was moved aside to .bad; using defaults", ex);
            Quarantine(path);
            return new T();
        }
    }

    /// <summary>Returns false when the file could not be written (already logged).</summary>
    public static bool Save<T>(string path, T value, JsonTypeInfo<T> typeInfo)
    {
        try
        {
            string text = JsonSerializer.Serialize(value, typeInfo);
            if (LastText.TryGetValue(path, out string? last) && last == text) return true; // nothing changed: no disk write

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temp = path + ".tmp";
            File.WriteAllText(temp, text, Utf8);
            File.Move(temp, path, overwrite: true);
            LastText[path] = text;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error($"Could not save {path}", ex);
            return false;
        }
    }

    private static void Quarantine(string path)
    {
        try
        {
            File.Move(path, path + ".bad", overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Could not move {path} aside", ex);
        }
    }
}

using System.Text.Encodings.Web;
using System.Text.Json;

namespace Winsentials.Core;

/// <summary>Shared JSON options so every settings file looks the same and stays pleasant to hand-edit.</summary>
internal static class JsonDefaults
{
    public static JsonSerializerOptions Create() => new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        // Keeps "Ctrl+Alt+C" readable instead of "Ctrl\u002BAlt\u002BC". The files are local config, not web output.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
}

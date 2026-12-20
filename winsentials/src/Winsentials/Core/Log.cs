using System;
using System.IO;
using System.Text;

namespace Winsentials.Core;

/// <summary>
/// Minimal file logger. Writes only when something is logged (no open handle, no timer, no thread);
/// rotates at 200 KB keeping one backup. Debug lines are dropped unless started with --debug.
/// </summary>
internal static class Log
{
    private const long MaxBytes = 200_000;
    private static readonly object Gate = new();
    private static readonly UTF8Encoding Utf8 = new(false);
    private static string? s_path;

    public static bool DebugEnabled { get; private set; }

    public static void Init(string path, bool debug)
    {
        s_path = path;
        DebugEnabled = debug;
    }

    public static void Debug(string message)
    {
        if (DebugEnabled) Write("DEBUG", message);
    }

    public static void Info(string message) => Write("INFO", message);

    public static void Warn(string message, Exception? ex = null) =>
        Write("WARN", ex is null ? message : $"{message}: {ex.Message}");

    public static void Error(string message, Exception? ex = null) =>
        Write("ERROR", ex is null ? message : $"{message}{Environment.NewLine}{ex}");

    private static void Write(string level, string message)
    {
        string? path = s_path;
        if (path is null) return;

        string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {level,-5} [{Environment.ProcessId}] {message}{Environment.NewLine}";
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var info = new FileInfo(path);
                if (info.Exists && info.Length > MaxBytes) File.Move(path, path + ".1", overwrite: true);
                File.AppendAllText(path, line, Utf8);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The logger is the last line of defence: if the disk is unavailable there is nowhere left to report it.
            }
        }
    }
}

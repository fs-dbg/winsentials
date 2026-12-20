using System;

namespace Winsentials.Core;

/// <summary>Lets utilities show a tray balloon without knowing anything about the tray.</summary>
internal static class Notifier
{
    public static Action<string, string, bool>? Handler { get; set; }

    public static void Show(string title, string message, bool warning = false)
    {
        try
        {
            Handler?.Invoke(title, message, warning);
        }
        catch (Exception ex)
        {
            Log.Warn("Could not show notification", ex);
        }
    }
}

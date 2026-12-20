using System;
using System.Threading;
using System.Windows.Forms;
using Winsentials.Core;
using Winsentials.Native;
using Winsentials.UI;

namespace Winsentials;

internal static class Program
{
    /// <summary>
    /// Command line: --minimized starts in the tray without opening the window (used by "Launch with Windows"),
    /// --debug enables verbose logging.
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        bool debug = Array.Exists(args, a => string.Equals(a, "--debug", StringComparison.OrdinalIgnoreCase));
        bool minimized = Array.Exists(args, a => string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));
        Log.Init(SettingsStore.LogFile, debug);

        using var mutex = new Mutex(true, @"Local\winsentials.SingleInstance", out bool isFirstInstance);
        if (!isFirstInstance)
        {
            // Ask the running instance to show its window, then leave.
            NativeMethods.PostMessageW(NativeMethods.HWND_BROADCAST, HostWindow.ShowMessage, 0, 0);
            return 0;
        }

        try
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (_, e) =>
            {
                Log.Error("Unhandled exception on the UI thread", e.Exception);
                Notifier.Show(AppInfo.Name, "Something went wrong. Details are in the log file.", warning: true);
            };
            AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("Fatal unhandled exception", e.ExceptionObject as Exception);

            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            Log.Info($"winsentials {AppInfo.Version} starting (pid {Environment.ProcessId}{(minimized ? ", minimized" : "")})");
            using var app = new TrayApp(minimized);
            Application.Run(app);
            return 0;
        }
        catch (Exception ex)
        {
            Log.Error("winsentials failed to start", ex);
            MessageBox.Show($"winsentials couldn't start:\n\n{ex.Message}\n\nLog: {SettingsStore.LogFile}", AppInfo.Name,
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
        finally
        {
            try { mutex.ReleaseMutex(); } catch (ApplicationException) { /* not owned: nothing to release */ }
        }
    }
}

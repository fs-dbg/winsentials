using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Windows.Forms;
using Winsentials.Core;
using Winsentials.Native;

namespace Winsentials.Utilities;

internal sealed class CenterWindowsSettings : UtilitySettings
{
    public CenterWindowsSettings()
    {
        Enabled = true;
        Hotkey = "Ctrl+Alt+C";
    }

    /// <summary>Leave fullscreen windows (games, F11 video players) alone.</summary>
    public bool IgnoreFullscreen { get; set; } = true;

    /// <summary>Maximized windows are left alone unless this is on, which restores them first and then centers them.</summary>
    public bool RestoreMaximized { get; set; }

    /// <summary>Executable names (e.g. "chrome.exe") that are never moved.</summary>
    public List<string> Exclusions { get; set; } = new();

    public override void Validate()
    {
        base.Validate();
        Exclusions = ExeNames.NormalizeList(Exclusions);
    }
}

[JsonSerializable(typeof(CenterWindowsSettings))]
internal sealed partial class CenterWindowsJson : JsonSerializerContext
{
    public static CenterWindowsJson Instance { get; } = new(JsonDefaults.Create());
}

/// <summary>
/// Instantly centers the active window in the work area of the monitor it is on. Holds no hooks, timers or
/// threads: the only cost is the shortcut registration, and only while the utility is enabled.
/// </summary>
internal sealed class CenterWindowsUtility : Utility<CenterWindowsSettings>
{
    private const uint MoveFlags = NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE;

    public override string Id => "centerwindows";
    public override string Name => "CenterWindows";
    public override string Description => "Centers the active window on its monitor with one shortcut.";
    public override string TrayText => "Center active window";

    protected override JsonTypeInfo<CenterWindowsSettings> JsonInfo => CenterWindowsJson.Instance.CenterWindowsSettings;

    public override Form CreateSettingsForm(UtilityManager manager) => new CenterWindowsSettingsForm(manager, this);

    public override void Trigger(TriggerSource source)
    {
        // A shortcut acts on the window you are using. A button click or tray menu has just taken the foreground
        // for winsentials or the taskbar, so there we use the topmost real application window instead.
        nint target = source == TriggerSource.Hotkey ? NativeMethods.GetForegroundWindow() : FindTopmostApplicationWindow();
        if (target == 0)
        {
            Report(source, CenterResult.Skipped("There is no window to center."));
            return;
        }
        Report(source, Center(target));
    }

    private void Report(TriggerSource source, CenterResult result)
    {
        switch (result.Kind)
        {
            case ResultKind.Failed:
                Log.Warn($"CenterWindows: {result.Message}");
                Notifier.Show(Name, result.Message, warning: true);
                break;
            case ResultKind.Skipped:
                if (Log.DebugEnabled) Log.Debug($"CenterWindows skipped: {result.Message}");
                if (source == TriggerSource.Manual) Notifier.Show(Name, result.Message);
                break;
        }
    }

    // ------------------------------------------------------------------ target selection

    /// <summary>Walks the Z-order from the top and returns the first window that is a normal application window.</summary>
    private static nint FindTopmostApplicationWindow()
    {
        uint ownPid = (uint)Environment.ProcessId;
        for (nint hwnd = NativeMethods.GetTopWindow(0); hwnd != 0; hwnd = NativeMethods.GetWindow(hwnd, NativeMethods.GW_HWNDNEXT))
        {
            if (WindowInfo.GetProcessId(hwnd) == ownPid) continue;
            if (StructuralSkipReason(hwnd) is null) return hwnd;
        }
        return 0;
    }

    /// <summary>Reasons a window is not a candidate at all, regardless of user settings.</summary>
    private static string? StructuralSkipReason(nint hwnd)
    {
        if (hwnd == 0 || !NativeMethods.IsWindow(hwnd) || !NativeMethods.IsWindowVisible(hwnd)) return "it isn't a visible window";
        if (hwnd == NativeMethods.GetShellWindow() || hwnd == NativeMethods.GetDesktopWindow()) return "it's the desktop";

        int style = WindowInfo.GetStyle(hwnd);
        if ((style & NativeMethods.WS_CHILD) != 0) return "it isn't a top-level window";
        if ((WindowInfo.GetExStyle(hwnd) & NativeMethods.WS_EX_TOOLWINDOW) != 0) return "it's a tool window";
        if (WindowInfo.ShellClasses.Contains(WindowInfo.GetClassName(hwnd))) return "it's part of the Windows shell";
        if (WindowInfo.IsCloaked(hwnd)) return "it's hidden";

        // No title bar and no resize frame means the app draws and positions the window itself (splash screens,
        // overlays, borderless games and custom-chrome windows that opt out of the standard frame).
        if ((style & NativeMethods.WS_CAPTION) != NativeMethods.WS_CAPTION && (style & NativeMethods.WS_THICKFRAME) == 0)
            return "it has no title bar or frame, so the app positions it itself";

        if (NativeMethods.IsIconic(hwnd)) return "it's minimized";
        return null;
    }

    /// <summary>Reasons that depend on the user's settings.</summary>
    private string? PolicySkipReason(nint hwnd)
    {
        string exe = WindowInfo.GetExeName(WindowInfo.GetProcessId(hwnd));
        if (exe.Length > 0 && (Settings.Exclusions.Contains(exe) || WindowInfo.SystemExes.Contains(exe))) return $"{exe} is excluded";
        if (NativeMethods.IsHungAppWindow(hwnd)) return "it isn't responding";
        if (Settings.IgnoreFullscreen && WindowInfo.IsFullscreen(hwnd)) return "it's fullscreen";
        if (!Settings.RestoreMaximized && NativeMethods.IsZoomed(hwnd)) return "it's maximized (see CenterWindows settings)";
        return null;
    }

    // ------------------------------------------------------------------ centering

    private CenterResult Center(nint hwnd)
    {
        string? reason = StructuralSkipReason(hwnd) ?? PolicySkipReason(hwnd);
        if (reason is not null) return CenterResult.Skipped($"Can't center this window: {reason}.");

        if (NativeMethods.IsZoomed(hwnd)) NativeMethods.ShowWindow(hwnd, NativeMethods.SW_RESTORE);

        if (!NativeMethods.GetWindowRect(hwnd, out Rect outer)) return CenterResult.Failed("Couldn't read the window's position.");

        // GetWindowRect includes the invisible resize borders Windows 10/11 add around a window. Center the
        // visible frame instead so the window looks centered, then shift by the difference.
        Rect visible = outer;
        if (NativeMethods.DwmGetWindowAttributeRect(hwnd, NativeMethods.DWMWA_EXTENDED_FRAME_BOUNDS, out Rect frame, (uint)Marshal.SizeOf<Rect>()) == 0
            && frame.Width > 0 && frame.Height > 0)
        {
            visible = frame;
        }

        // The nearest monitor by overlap, so a window straddling two screens centers on the one it mostly occupies.
        // The process is per-monitor DPI aware, so every rectangle here is in physical pixels of one shared space.
        nint monitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
        MonitorInfo info = new() { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == 0 || !NativeMethods.GetMonitorInfoW(monitor, ref info)) return CenterResult.Failed("Couldn't determine which monitor the window is on.");

        Rect work = info.Work; // excludes the taskbar and docked toolbars
        int x = CenterAxis(work.Left, work.Right, visible.Width) - (visible.Left - outer.Left);
        int y = CenterAxis(work.Top, work.Bottom, visible.Height) - (visible.Top - outer.Top);

        if (x == outer.Left && y == outer.Top) return CenterResult.AlreadyCentered;

        if (!NativeMethods.SetWindowPos(hwnd, 0, x, y, 0, 0, MoveFlags))
        {
            int error = Marshal.GetLastPInvokeError();
            return error == NativeMethods.ERROR_ACCESS_DENIED
                ? CenterResult.Failed("Windows blocked the move because that app is running as administrator. Run winsentials as administrator or exclude the app.")
                : CenterResult.Failed($"Windows refused to move the window (error {error}).");
        }
        return CenterResult.Moved;
    }

    /// <summary>Centers a span of <paramref name="size"/> in [start, end); a span that doesn't fit is aligned to start.</summary>
    internal static int CenterAxis(int start, int end, int size) =>
        size >= end - start ? start : start + (end - start - size) / 2;

    private enum ResultKind { Moved, AlreadyCentered, Skipped, Failed }

    private readonly record struct CenterResult(ResultKind Kind, string Message)
    {
        public static readonly CenterResult Moved = new(ResultKind.Moved, "");
        public static readonly CenterResult AlreadyCentered = new(ResultKind.AlreadyCentered, "");
        public static CenterResult Skipped(string message) => new(ResultKind.Skipped, message);
        public static CenterResult Failed(string message) => new(ResultKind.Failed, message);
    }
}

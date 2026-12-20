using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Windows.Forms;
using Winsentials.Core;
using Winsentials.Native;

namespace Winsentials.Utilities;

internal sealed class Love4wallpaperSettings : UtilitySettings
{
    public Love4wallpaperSettings()
    {
        // The only utility that acts on its own without being asked, so it starts off until the user opts in.
        Enabled = false;
        Hotkey = null;
    }

    /// <summary>Never minimize fullscreen windows (games, F11 video).</summary>
    public bool IgnoreFullscreen { get; set; } = true;

    /// <summary>Skip windows that are already minimized.</summary>
    public bool IgnoreMinimized { get; set; } = true;

    /// <summary>Never minimize winsentials' own windows, and don't treat switching to them as leaving another app.</summary>
    public bool IgnoreSelf { get; set; } = true;

    /// <summary>Executable names (e.g. "obs64.exe") that are never minimized.</summary>
    public List<string> Exclusions { get; set; } = new();

    public override void Validate()
    {
        base.Validate();
        Hotkey = null; // this utility has no shortcut
        Exclusions = ExeNames.NormalizeList(Exclusions);
    }
}

[JsonSerializable(typeof(Love4wallpaperSettings))]
internal sealed partial class Love4wallpaperJson : JsonSerializerContext
{
    public static Love4wallpaperJson Instance { get; } = new(JsonDefaults.Create());
}

/// <summary>
/// C# port of Love4wallpaper (https://github.com/fs-dbg/Love4wallpaper): minimizes the previously focused
/// window when focus moves to another application, so the wallpaper stays visible.
///
/// Event driven, no polling: a WinEvent hook reports foreground changes, a 120 ms debounce timer waits for the
/// foreground to settle (Alt+Tab overlays and taskbar flicker never trigger anything), and ShowWindowAsync
/// minimizes without blocking on hung applications or stealing focus.
/// </summary>
internal sealed unsafe class Love4wallpaperUtility : Utility<Love4wallpaperSettings>
{
    private const uint EventSystemForeground = 0x0003;
    private const uint WinEventOutOfContext = 0x0000;
    private const uint WinEventSkipOwnProcess = 0x0002;
    private const int SettleMilliseconds = 120;

    // The WinEvent callback is a static unmanaged function pointer (no delegate to keep alive or marshal).
    private static Love4wallpaperUtility? s_active;

    private readonly record struct Snapshot(nint Owner, nint Top);

    private nint _hook;
    private System.Windows.Forms.Timer? _settleTimer;
    private Snapshot? _current; // last settled real window

    public override string Id => "love4wallpaper";
    public override string Name => "Love4wallpaper";
    public override string Description => "Minimizes windows when you switch away, so your wallpaper stays visible.";
    public override string TrayText => "Minimize on focus loss";
    public override bool SupportsManualTrigger => false;
    public override bool SupportsHotkey => false;

    protected override JsonTypeInfo<Love4wallpaperSettings> JsonInfo => Love4wallpaperJson.Instance.Love4wallpaperSettings;

    public override Form CreateSettingsForm(UtilityManager manager) => new Love4wallpaperSettingsForm(manager, this);

    public override void OnStart()
    {
        s_active = this;
        _settleTimer = new System.Windows.Forms.Timer { Interval = SettleMilliseconds };
        _settleTimer.Tick += OnSettleTick;
        _current = TakeSnapshot(NativeMethods.GetForegroundWindow());

        // Out-of-context hooks are delivered through this thread's message loop (the UI thread).
        _hook = NativeMethods.SetWinEventHook(EventSystemForeground, EventSystemForeground, 0, &OnForegroundEvent, 0, 0,
            WinEventOutOfContext | WinEventSkipOwnProcess);
        if (_hook == 0) throw new Win32Exception(Marshal.GetLastPInvokeError(), "SetWinEventHook failed");
    }

    public override void OnStop()
    {
        if (_hook != 0)
        {
            NativeMethods.UnhookWinEvent(_hook);
            _hook = 0;
        }
        if (_settleTimer is not null)
        {
            _settleTimer.Stop();
            _settleTimer.Tick -= OnSettleTick;
            _settleTimer.Dispose();
            _settleTimer = null;
        }
        if (ReferenceEquals(s_active, this)) s_active = null;
        _current = null;
    }

    [UnmanagedCallersOnly]
    private static void OnForegroundEvent(nint hook, uint eventType, nint hwnd, int idObject, int idChild, uint thread, uint time)
    {
        try
        {
            // Re-arming the timer restarts the debounce window.
            System.Windows.Forms.Timer? timer = s_active?._settleTimer;
            if (timer is null) return;
            timer.Stop();
            timer.Start();
        }
        catch (Exception ex)
        {
            Log.Error("Love4wallpaper foreground callback failed", ex); // exceptions must never cross the native boundary
        }
    }

    private void OnSettleTick(object? sender, EventArgs e)
    {
        _settleTimer?.Stop();
        try
        {
            Settle();
        }
        catch (Exception ex)
        {
            Log.Error("Love4wallpaper failed while handling a focus change", ex);
        }
    }

    private void Settle()
    {
        Snapshot? now = TakeSnapshot(NativeMethods.GetForegroundWindow());
        if (now is null)
        {
            if (Log.DebugEnabled) Log.Debug("Love4wallpaper: foreground is shell/transient, ignoring");
            return; // keep the last real window as current
        }

        Snapshot? previous = _current;
        _current = now;
        if (previous is null || previous.Value.Owner == now.Value.Owner) return; // nothing before, or same app (dialog / owned window)

        // Some apps hide their owner window and show an owned one instead.
        nint target = NativeMethods.IsWindowVisible(previous.Value.Owner) ? previous.Value.Owner : previous.Value.Top;
        string? reason = SkipReason(target);
        if (reason is not null)
        {
            if (Log.DebugEnabled) Log.Debug($"Love4wallpaper: not minimizing {WindowInfo.Describe(target)}: {reason}");
            return;
        }

        if (Log.DebugEnabled) Log.Debug($"Love4wallpaper: minimizing {WindowInfo.Describe(target)}");
        // Async + no-activate: no hang on frozen apps, no focus steal, no retrigger.
        NativeMethods.ShowWindowAsync(target, NativeMethods.SW_SHOWMINNOACTIVE);
    }

    private Snapshot? TakeSnapshot(nint hwnd)
    {
        if (hwnd == 0 || !NativeMethods.IsWindow(hwnd) || IsTransient(hwnd)) return null;
        nint root = NativeMethods.GetAncestor(hwnd, NativeMethods.GA_ROOTOWNER);
        return new Snapshot(root != 0 ? root : hwnd, hwnd);
    }

    /// <summary>Windows that never count as "the app you switched to".</summary>
    private bool IsTransient(nint hwnd)
    {
        if (WindowInfo.ShellClasses.Contains(WindowInfo.GetClassName(hwnd))) return true;

        uint pid = WindowInfo.GetProcessId(hwnd);
        if (pid == (uint)Environment.ProcessId)
        {
            // Our hidden helper windows (tray, shortcuts) are always transient. Our visible windows are too when
            // "ignore own windows" is on, so using winsentials never minimizes the app you were in.
            return Settings.IgnoreSelf || !NativeMethods.IsWindowVisible(hwnd);
        }
        return WindowInfo.SystemExes.Contains(WindowInfo.GetExeName(pid));
    }

    private string? SkipReason(nint hwnd)
    {
        Love4wallpaperSettings s = Settings;
        if (!NativeMethods.IsWindow(hwnd) || !NativeMethods.IsWindowVisible(hwnd)) return "gone or invisible";
        if (s.IgnoreMinimized && NativeMethods.IsIconic(hwnd)) return "already minimized";

        // Windows without a minimize button are left alone on purpose (dialogs, tool panels).
        if ((WindowInfo.GetStyle(hwnd) & NativeMethods.WS_MINIMIZEBOX) == 0) return "no minimize box";
        if ((WindowInfo.GetExStyle(hwnd) & NativeMethods.WS_EX_TOOLWINDOW) != 0) return "tool window";
        if (WindowInfo.ShellClasses.Contains(WindowInfo.GetClassName(hwnd))) return "shell class";
        if (WindowInfo.IsCloaked(hwnd)) return "cloaked";

        uint pid = WindowInfo.GetProcessId(hwnd);
        if (s.IgnoreSelf && pid == (uint)Environment.ProcessId) return "own window";

        string exe = WindowInfo.GetExeName(pid);
        if (s.Exclusions.Contains(exe) || WindowInfo.SystemExes.Contains(exe)) return $"excluded ({exe})";
        if (s.IgnoreFullscreen && WindowInfo.IsFullscreen(hwnd)) return "fullscreen";
        return null;
    }
}

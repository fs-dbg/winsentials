using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace Winsentials.Native;

/// <summary>Window inspection helpers shared by every utility.</summary>
internal static unsafe class WindowInfo
{
    /// <summary>
    /// Windows that grab the foreground briefly (Start, Alt+Tab, taskbar, desktop...). They never count as
    /// "the app you switched to" and are never treated as targets. List taken from Love4wallpaper.
    /// </summary>
    public static readonly HashSet<string> ShellClasses = new(StringComparer.Ordinal)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd",
        "XamlExplorerHostIslandWindow", "MultitaskingViewFrame", "ForegroundStaging",
        "TaskListThumbnailWnd", "TopLevelWindowForOverflowXamlIsland",
        "NotifyIconOverflowWindow", "Windows.UI.Core.CoreWindow", "TaskSwitcherWnd",
        "TaskSwitcherOverlayWnd", "Shell_InputSwitchTopLevelWindow", "#32768",
    };

    /// <summary>Lower-case executable names of Windows system UI processes.</summary>
    public static readonly HashSet<string> SystemExes = new(StringComparer.Ordinal)
    {
        "startmenuexperiencehost.exe", "searchhost.exe", "searchapp.exe",
        "shellexperiencehost.exe", "textinputhost.exe", "lockapp.exe", "logonui.exe",
        "dwm.exe", "sihost.exe",
    };

    public static int GetStyle(nint hwnd) => NativeMethods.GetWindowLongW(hwnd, NativeMethods.GWL_STYLE);
    public static int GetExStyle(nint hwnd) => NativeMethods.GetWindowLongW(hwnd, NativeMethods.GWL_EXSTYLE);

    public static string GetClassName(nint hwnd)
    {
        char* buffer = stackalloc char[256];
        int length = NativeMethods.GetClassNameW(hwnd, buffer, 256);
        return length > 0 ? new string(buffer, 0, length) : string.Empty;
    }

    public static uint GetProcessId(nint hwnd)
    {
        NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
        return pid;
    }

    /// <summary>Lower-case executable file name for a process id, or "" when it can't be opened (protected process).</summary>
    public static string GetExeName(uint pid)
    {
        nint handle = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (handle == 0) return string.Empty;
        try
        {
            char* buffer = stackalloc char[1024];
            uint size = 1024;
            if (!NativeMethods.QueryFullProcessImageNameW(handle, 0, buffer, ref size) || size == 0) return string.Empty;
            return Path.GetFileName(new string(buffer, 0, (int)size)).ToLowerInvariant();
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    /// <summary>True for windows that DWM is hiding (e.g. UWP apps on another virtual desktop).</summary>
    public static bool IsCloaked(nint hwnd)
    {
        int hr = NativeMethods.DwmGetWindowAttributeInt(hwnd, NativeMethods.DWMWA_CLOAKED, out int cloaked, sizeof(int));
        return hr == 0 && cloaked != 0;
    }

    /// <summary>
    /// Fullscreen heuristic from Love4wallpaper: the window covers its whole monitor AND either has no caption
    /// (borderless fullscreen) or matches the monitor rectangle exactly (F11-style fullscreen). A normal maximized
    /// window has a caption and overshoots the monitor by its invisible resize border, so it does not match.
    /// </summary>
    public static bool IsFullscreen(nint hwnd)
    {
        if (!NativeMethods.GetWindowRect(hwnd, out Rect w)) return false;
        nint monitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
        MonitorInfo info = new() { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == 0 || !NativeMethods.GetMonitorInfoW(monitor, ref info)) return false;

        Rect m = info.Monitor;
        bool covers = w.Left <= m.Left && w.Top <= m.Top && w.Right >= m.Right && w.Bottom >= m.Bottom;
        if (!covers) return false;
        if ((GetStyle(hwnd) & NativeMethods.WS_CAPTION) != NativeMethods.WS_CAPTION) return true;
        return w.Left == m.Left && w.Top == m.Top && w.Right == m.Right && w.Bottom == m.Bottom;
    }

    /// <summary>Short description for debug logs. Only call when debug logging is on.</summary>
    public static string Describe(nint hwnd)
    {
        string exe = GetExeName(GetProcessId(hwnd));
        return $"{(exe.Length > 0 ? exe : "?")} [{GetClassName(hwnd)}] ({hwnd})";
    }
}
